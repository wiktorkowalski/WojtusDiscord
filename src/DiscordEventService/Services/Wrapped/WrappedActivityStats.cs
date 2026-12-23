using System.Text.RegularExpressions;
using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

// Games, the Spotify marker and devices: what presence says people did with the client open.
// Presence knows what runs, not who looks at it, so every number comes in two kinds: all the
// time the game was open, and the time with somebody at the keyboard (PresenceTimeline).
internal sealed partial class WrappedActivityStats
{
    // Until the end of 2026 a client that closed stayed stored as online, so the device hours are wrong.
    private const int FirstYearWithDevices = 2027;

    // Somebody counts as a player of a game from half an hour up.
    private const double MinGameSeconds = 1800;

    // Presence says that Spotify plays, not what: the tracks are the time at three and a half
    // minutes a song, a size to picture and nothing more exact.
    private const double TrackSeconds = 210;

    // Launchers, overlays, tools and statuses of game servers report themselves as games; nobody
    // "plays" them.
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CurseForge", "Modrinth", "Modrinth App", "Steam", "Epic Games Launcher", "Battle.net", "Medal", "Overwolf",
        "Wallpaper Engine", "Rockstar Games Launcher", "EA", "EA app", "Ubisoft Connect", "GOG Galaxy", "Riot Client",
        "Minecraft Launcher", "Xbox", "Custom Status", "Spotify", "Offline", "rythm.fm", "Lossless Scaling", "3DMark",
        "yuzu", "Legacy 15", "Towns and Kingdoms EU",
    };

    // Minecraft under another name: its third-party clients and mods, the modpacks a launcher
    // reports by their own name, and a launcher profile somebody named themselves ("Ogulniega
    // Minecraft"). The spin-offs are games of their own.
    private static readonly HashSet<string> MinecraftClients = new(StringComparer.OrdinalIgnoreCase)
    {
        "Feather", "Feather Client", "Lunar Client", "Badlion Client", "LabyMod", "Essential Mod", "RLCraft",
        "GregTech : New Horizons", "GregTech: New Horizons", "Society - Sunlit Valley", "Society: Sunlit Valley",
    };

    private static readonly string[] MinecraftSpinOffs = ["Dungeons", "Legends", "Story Mode", "Earth", "Education"];

    // One game under two names that share no words; by key (Key).
    private static readonly Dictionary<string, string> SameGame = new()
    {
        ["legends of idleon mmo"] = "idleon",
        ["tmodloader"] = "terraria",
        ["bg3"] = "baldur s gate 3",
    };

    private static readonly Dictionary<string, string> RomanNumerals = new()
    {
        ["ii"] = "2",
        ["iii"] = "3",
        ["iv"] = "4",
        ["v"] = "5",
        ["vi"] = "6",
        ["vii"] = "7",
        ["viii"] = "8",
        ["ix"] = "9",
        ["x"] = "10",
    };

    private static readonly HashSet<string> EditionKinds =
        ["enhanced", "definitive", "special", "complete", "deluxe", "ultimate", "anniversary", "gold", "legendary"];

    private readonly WrappedSlice _slice;
    private readonly Lazy<List<Play>> _plays;
    private readonly Lazy<Dictionary<string, string>> _names;
    private readonly Lazy<Dictionary<(ulong UserId, string Game), GameTally>> _tallies;
    private readonly Lazy<Dictionary<string, int>> _players;
    private readonly Lazy<Together> _together;
    private readonly Lazy<Dictionary<ulong, double>> _listening;

    public WrappedActivityStats(WrappedSlice slice)
    {
        _slice = slice;
        _plays = new(Plays);
        _names = new(Names);
        _tallies = new(Tallies);
        _players = new(() => _tallies.Value.Where(t => t.Value.Seconds >= MinGameSeconds).GroupBy(t => t.Key.Game).ToDictionary(g => g.Key, g => g.Count()));
        _together = new(BuildTogether);
        _listening = new(() => Listening().GroupBy(a => a.UserId)
            .Select(g => (g.Key, Seconds: g.Sum(a => a.Seconds)))
            .Where(l => l.Seconds >= 3600)
            .ToDictionary(l => l.Key, l => l.Seconds));
    }

    // Not a status line ("/help | carl.gg"), a queue counter, or an editor's "file — project".
    private static bool IsGame(ActivitySession session) =>
        session.Type == PresenceTimeline.Playing
        && !NotGames.Contains(Clean(session.Name))
        && !session.Name.Contains(" | ", StringComparison.Ordinal)
        && !session.Name.Contains(" — ", StringComparison.Ordinal)
        && !Counter().IsMatch(session.Name);

    // The title without what a client or an overlay adds to it: "Rocket League with Medal",
    // "Baldur's Gate 3 (2560x1440) - (Vulkan)", "osu!(lazer)", "AION 2 Playtest", "HELLDIVERS™ 2".
    // And Minecraft is Minecraft in any client or modpack.
    internal static string Clean(string name)
    {
        var clean = Trademark().Replace(name, string.Empty);
        clean = Spaces().Replace(Bracketed().Replace(clean, " "), " ").Trim();
        while (true)
        {
            var shorter = Addition().Replace(clean, string.Empty).TrimEnd(' ', '-', '–');
            if (shorter == clean)
                break;

            clean = shorter;
        }

        if (clean.Length == 0)
            return name.Trim();

        var minecraft = MinecraftClients.Contains(clean)
            || Modpack().IsMatch(clean)
            || (clean.Contains("minecraft", StringComparison.OrdinalIgnoreCase)
                && !NotGames.Contains(clean)
                && !MinecraftSpinOffs.Any(s => clean.Contains(s, StringComparison.OrdinalIgnoreCase)));
        return minecraft ? "Minecraft" : clean;
    }

    // What makes two spellings one game: the words of the title, lowercase, numbers as digits and
    // no edition. "ROBLOX" and "Roblox", "Baldur's Gate III" and "Baldur's Gate 3", "Grand Theft
    // Auto V Legacy" and "... Enhanced", "Skyrim - Special Edition" and "Skyrim Special Edition".
    internal static string Key(string name)
    {
        var clean = Clean(name).ToLowerInvariant();
        var words = TitleWord().Matches(clean).Select(m => RomanNumerals.GetValueOrDefault(m.Value, m.Value)).ToList();
        if (words.Count == 0)
            return clean;

        if (words.Count > 2 && words[^1] == "edition")
        {
            words.RemoveAt(words.Count - 1);
            if (words.Count > 4 && words[^4..] is ["game", "of", "the", "year"])
                words.RemoveRange(words.Count - 4, 4);
            else if (words.Count > 1 && EditionKinds.Contains(words[^1]))
                words.RemoveAt(words.Count - 1);
        }

        // "… V Legacy", "… V Enhanced", "… GOTY Enhanced": an edition named after the number.
        while (words.Count > 1
            && (words[^1] == "goty" || (words[^1] is "legacy" or "enhanced" && (char.IsDigit(words[^2][0]) || words[^2] == "goty"))))
            words.RemoveAt(words.Count - 1);

        var key = string.Join(' ', words);
        return SameGame.GetValueOrDefault(key, key);
    }

    private List<Play> Plays()
    {
        var plays = _slice.Activities.Where(IsGame).Select(a => (Key: Key(a.Name), Session: a)).ToList();
        var alias = Aliases([.. plays.Select(p => p.Key).Distinct()]);
        return [.. plays.Select(p => new Play(alias.GetValueOrDefault(p.Key, p.Key), p.Session))];
    }

    // A title that is the tail of a longer one is that game under a shorter name: "skyrim special
    // edition" under "the elder scrolls v skyrim special edition". Two words at least, and only
    // when the longer titles are one game themselves; "legends" alone could be anybody's.
    internal static Dictionary<string, string> Aliases(IReadOnlyCollection<string> keys)
    {
        var words = keys.ToDictionary(k => k, k => k.Split(' '));
        static bool EndsWith(string[] title, string[] tail) =>
            title.Length > tail.Length && title.AsSpan(title.Length - tail.Length).SequenceEqual(tail);

        Dictionary<string, string> alias = [];
        foreach (var (key, own) in words)
        {
            if (own.Length < 2)
                continue;

            var longer = words.Where(w => EndsWith(w.Value, own)).Select(w => w.Key).ToList();
            if (longer.Count == 0)
                continue;

            var longest = longer.OrderByDescending(l => words[l].Length).ThenBy(l => l, StringComparer.Ordinal).First();
            if (longer.All(l => l == longest || EndsWith(words[longest], words[l])))
                alias[key] = longest;
        }

        return alias;
    }

    private IEnumerable<ActivitySession> Listening() => _slice.Activities.Where(a => a.Type == PresenceTimeline.Listening);

    // ---- Games ----

    public WrappedGamesDto? Games(ulong userId)
    {
        var own = _tallies.Value.Where(t => t.Key.UserId == userId).ToList();
        var played = own.Where(t => t.Value.Seconds >= MinGameSeconds)
            .OrderByDescending(t => t.Value.ActiveSeconds).ThenBy(t => t.Key.Game, StringComparer.Ordinal)
            .ToList();
        var active = played.Sum(t => t.Value.ActiveSeconds);
        if (active < 2 * 3600)
            return null;

        var topShare = WrappedSlice.Share(played[0].Value.ActiveSeconds, active);
        var loyalty = topShare >= 0.7 ? "monogamy"
            : topShare <= 0.35 && played.Count(t => t.Value.Seconds >= 7200) >= 5 ? "hopper"
            : "collector";

        // A game that mostly ran with nobody there: at least ten idle hours, and more idle than not.
        var afk = played
            .Where(t => t.Value.Seconds >= 20 * 3600 && t.Value.IdleSeconds >= 10 * 3600 && t.Value.IdleSeconds >= 0.5 * t.Value.Seconds)
            .OrderByDescending(t => t.Value.IdleSeconds).ThenBy(t => t.Key.Game, StringComparer.Ordinal)
            .FirstOrDefault();

        var plays = _plays.Value.Where(p => p.Session.UserId == userId).ToList();
        var longest = plays.OrderByDescending(p => p.Session.ActiveSeconds).ThenBy(p => p.Session.StartUtc).First();

        // Still playing after one at night with work or school in the morning.
        var lateNights = plays
            .Select(p => (Play: p, End: WrappedPeriod.ToLocal(p.Session.EndUtc)))
            .Where(p => p.End.Hour is >= 1 and < 6
                && p.End.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
                && p.Play.Session.Seconds >= 1800
                && p.Play.Session.ActiveSeconds >= 0.5 * p.Play.Session.Seconds)
            .ToList();
        var latest = lateNights.OrderByDescending(p => p.End.TimeOfDay).ThenBy(p => p.End).FirstOrDefault();

        var company = _together.Value.Pairs
            .Where(p => p.Key.First == userId || p.Key.Second == userId)
            .Select(p => (Other: p.Key.First == userId ? p.Key.Second : p.Key.First, p.Key.Game, Seconds: p.Value))
            .Where(p => _slice.Data.IsPresentable(p.Other))
            .GroupBy(p => p.Other)
            .Select(g => (Other: g.Key, Seconds: g.Sum(p => p.Seconds), Game: g.OrderByDescending(p => p.Seconds).ThenBy(p => p.Game, StringComparer.Ordinal).First().Game))
            .Where(c => c.Seconds >= 3 * 3600)
            .OrderByDescending(c => c.Seconds).ThenBy(c => c.Other)
            .FirstOrDefault();

        return new WrappedGamesDto(
            WrappedSlice.Hours(active),
            WrappedSlice.Hours(played.Sum(t => t.Value.Seconds)),
            played.Count,
            [.. played.Take(3).Select(t => GameDto(t.Key.Game, t.Value))],
            loyalty,
            topShare,
            afk.Value is null ? null : GameDto(afk.Key.Game, afk.Value),
            _names.Value[longest.Game],
            WrappedSlice.Hours(longest.Session.ActiveSeconds),
            latest.Play is null ? null : _names.Value[latest.Play.Game],
            latest.Play is null ? null : WrappedSlice.LocalStamp(latest.Play.Session.EndUtc),
            lateNights.Select(p => DateOnly.FromDateTime(p.End)).Distinct().Count(),
            company.Other == 0 ? null : new WrappedPersonValueDto(_slice.Member(company.Other), WrappedSlice.Hours(company.Seconds)),
            company.Other == 0 ? null : _names.Value[company.Game],
            [.. own.Where(t => t.Value.Seconds >= 600 && t.Value.Seconds < 7200 && t.Value.Days.Count == 1)
                .OrderByDescending(t => t.Value.Seconds).ThenBy(t => t.Key.Game, StringComparer.Ordinal)
                .Take(5)
                .Select(t => _names.Value[t.Key.Game])]);
    }

    public WrappedServerGamesDto? ServerGames()
    {
        var played = _tallies.Value.Where(t => t.Value.Seconds >= MinGameSeconds).ToList();
        var active = played.Sum(t => t.Value.ActiveSeconds);
        if (active < 10 * 3600)
            return null;

        // The game of the year is the one the most people really played, not the one somebody left running.
        var games = played.GroupBy(t => t.Key.Game)
            .Select(g => (
                Game: g.Key,
                Fans: g.Count(t => t.Value.ActiveSeconds >= 7200),
                Tally: new GameTally
                {
                    Seconds = g.Sum(t => t.Value.Seconds),
                    ActiveSeconds = g.Sum(t => t.Value.ActiveSeconds),
                    Days = [.. g.SelectMany(t => t.Value.Days)],
                }))
            .OrderByDescending(g => g.Fans).ThenByDescending(g => g.Tally.ActiveSeconds).ThenBy(g => g.Game, StringComparer.Ordinal)
            .ToList();

        var byPlayer = played.GroupBy(t => t.Key.UserId).ToDictionary(g => g.Key, g => g.Sum(t => t.Value.ActiveSeconds));
        var squad = _together.Value.Squad;
        return new WrappedServerGamesDto(
            WrappedSlice.Hours(active),
            games.Count,
            byPlayer.Count(p => p.Value >= 7200),
            [.. games.Take(5).Select(g => GameDto(g.Game, g.Tally, g.Fans))],
            squad is null
                ? null
                : new WrappedSquadDto(
                    _names.Value[squad.Game], squad.AtUtc, squad.Players.Length,
                    [.. squad.Players.Where(_slice.Data.IsPresentable).Select(_slice.Member)]),
            _slice.Top(byPlayer, 1, WrappedSlice.Hours).FirstOrDefault());
    }

    // The member's main game with their share of everybody's hours in it, for the awards.
    public (string? Game, double ActiveHours, double ShareOfGame, int Players, int Games) GameProfile(ulong userId)
    {
        var played = _tallies.Value.Where(t => t.Key.UserId == userId && t.Value.Seconds >= MinGameSeconds)
            .OrderByDescending(t => t.Value.ActiveSeconds).ThenBy(t => t.Key.Game, StringComparer.Ordinal)
            .ToList();
        if (played.Count == 0)
            return (null, 0, 0, 0, 0);

        var everybody = _tallies.Value.Where(t => t.Key.Game == played[0].Key.Game).Sum(t => t.Value.ActiveSeconds);
        return (
            _names.Value[played[0].Key.Game],
            WrappedSlice.Hours(played[0].Value.ActiveSeconds),
            WrappedSlice.Share(played[0].Value.ActiveSeconds, everybody),
            _players.Value.GetValueOrDefault(played[0].Key.Game),
            played.Count);
    }

    private WrappedGameDto GameDto(string game, GameTally tally, int? players = null) => new(
        _names.Value[game],
        WrappedSlice.Hours(tally.Seconds),
        WrappedSlice.Hours(tally.ActiveSeconds),
        tally.Days.Count,
        players ?? _players.Value.GetValueOrDefault(game));

    // ---- Music and devices ----

    public WrappedListeningDto? Listening(ulong userId)
    {
        if (!_listening.Value.TryGetValue(userId, out var seconds))
            return null;

        var sessions = Listening().Where(a => a.UserId == userId).ToList();
        return new WrappedListeningDto(
            WrappedSlice.Hours(seconds),
            sessions.Select(s => DateOnly.FromDateTime(WrappedPeriod.ToLocal(s.StartUtc))).Distinct().Count(),
            sessions.Count,
            WrappedSlice.Hours(sessions.Max(s => s.Seconds)),
            (int)Math.Round(seconds / TrackSeconds / 10) * 10,
            _slice.Rank(_listening.Value, userId),
            _listening.Value.Count);
    }

    public WrappedPersonValueDto? TopListener() =>
        _slice.Top(_listening.Value.Where(l => l.Value >= 5 * 3600), 1, WrappedSlice.Hours).FirstOrDefault();

    public double ListeningSeconds(ulong userId) => _listening.Value.GetValueOrDefault(userId);

    public WrappedDevicesDto? Devices(ulong userId)
    {
        if (_slice.Period.Year is not >= FirstYearWithDevices)
            return null;

        var rows = _slice.Data.DeviceTime
            .Where(d => d.UserId == userId && d.Year == _slice.Period.Year)
            .ToList();
        var online = rows.Sum(d => d.OnlineSeconds);
        if (online < 20 * 3600)
            return null;

        var desktop = WrappedSlice.Share(rows.Sum(d => d.DesktopSeconds), online);
        var mobile = WrappedSlice.Share(rows.Sum(d => d.MobileSeconds), online);
        var web = WrappedSlice.Share(rows.Sum(d => d.WebSeconds), online);
        var label = web >= 0.5 ? "browser"
            : mobile >= 0.6 && desktop < 0.4 ? "phone"
            : desktop >= 0.6 && mobile < 0.4 ? "desktop"
            : "both";
        return new WrappedDevicesDto(WrappedSlice.Hours(online), desktop, mobile, web, label);
    }

    // ---- Building blocks ----

    // The spelling the most hours were played under.
    private Dictionary<string, string> Names() =>
        _plays.Value.GroupBy(p => p.Game).ToDictionary(
            g => g.Key,
            g => g.GroupBy(p => Clean(p.Session.Name))
                .OrderByDescending(n => n.Sum(p => p.Session.Seconds))
                .ThenBy(n => n.Key, StringComparer.Ordinal)
                .First().Key);

    private Dictionary<(ulong UserId, string Game), GameTally> Tallies()
    {
        Dictionary<(ulong, string), GameTally> tallies = [];
        foreach (var play in _plays.Value)
        {
            var key = (play.Session.UserId, play.Game);
            if (!tallies.TryGetValue(key, out var tally))
                tallies[key] = tally = new GameTally();

            tally.Seconds += play.Session.Seconds;
            tally.ActiveSeconds += play.Session.ActiveSeconds;
            tally.Days.Add(DateOnly.FromDateTime(WrappedPeriod.ToLocal(play.Session.StartUtc)));
        }

        return tallies;
    }

    // Who had the same game open at the same time, per game: one sweep over its sessions.
    private Together BuildTogether()
    {
        var together = new Together();
        foreach (var game in _plays.Value.GroupBy(p => p.Game))
        {
            List<(DateTime At, bool Enter, ulong UserId)> events = [];
            foreach (var play in game)
            {
                if (play.Session.EndUtc <= play.Session.StartUtc)
                    continue;

                events.Add((play.Session.StartUtc, true, play.Session.UserId));
                events.Add((play.Session.EndUtc, false, play.Session.UserId));
            }

            events.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Enter.CompareTo(b.Enter));
            Dictionary<ulong, int> present = [];
            DateTime cursor = default;
            foreach (var (at, enter, userId) in events)
            {
                if (at > cursor && present.Count >= 2)
                {
                    var seconds = (at - cursor).TotalSeconds;
                    var players = present.Keys.Order().ToArray();
                    for (var i = 0; i < players.Length; i++)
                    {
                        for (var j = i + 1; j < players.Length; j++)
                        {
                            var key = (players[i], players[j], game.Key);
                            together.Pairs[key] = together.Pairs.GetValueOrDefault(key) + seconds;
                        }
                    }

                    // A full squad: three or more in one game for at least ten minutes.
                    if (players.Length >= 3 && seconds >= 600
                        && (together.Squad is null || players.Length > together.Squad.Players.Length
                            || (players.Length == together.Squad.Players.Length && cursor < together.Squad.AtUtc)))
                        together.Squad = new Squad(game.Key, cursor, players);
                }

                cursor = at;
                var count = present.GetValueOrDefault(userId) + (enter ? 1 : -1);
                if (count > 0)
                    present[userId] = count;
                else
                    present.Remove(userId);
            }
        }

        return together;
    }

    [GeneratedRegex(@"\s+(?:with Medal|Demo|Playtest)$", RegexOptions.IgnoreCase)]
    private static partial Regex Addition();

    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex("[™®©]")]
    private static partial Regex Trademark();

    [GeneratedRegex(@"^(?:All The Mods|StoneBlock|SkyFactory)\s*\d*$", RegexOptions.IgnoreCase)]
    private static partial Regex Modpack();

    // "Playing 3/10": a queue counter some bot or client puts in the name.
    [GeneratedRegex(@"\d+\s*/\s*\d+")]
    private static partial Regex Counter();

    [GeneratedRegex(@"[\p{L}\p{Nd}]+")]
    private static partial Regex TitleWord();

    private sealed record Play(string Game, ActivitySession Session);

    private sealed record Squad(string Game, DateTime AtUtc, ulong[] Players);

    private sealed class GameTally
    {
        public double Seconds { get; set; }
        public double ActiveSeconds { get; set; }
        public HashSet<DateOnly> Days { get; init; } = [];

        public double IdleSeconds => Seconds - ActiveSeconds;
    }

    private sealed class Together
    {
        public Dictionary<(ulong First, ulong Second, string Game), double> Pairs { get; } = [];
        public Squad? Squad { get; set; }
    }
}
