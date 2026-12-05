using System.Globalization;
using System.Text.RegularExpressions;
using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

// One period of the dataset: the facts that fall into it, indexed the ways the calculators
// ask for them. Built once per period and shared by the server story and every personal one.
internal sealed partial class WrappedSlice
{
    // A voice channel people are parked in does not count as time together. Discord keeps the
    // guild's AFK channel id in the guild settings, which the bot does not store, so the name decides.
    private static bool IsAfkChannel(WrappedChannel? channel) =>
        channel is not null && channel.Name.Contains("afk", StringComparison.OrdinalIgnoreCase);

    public WrappedSlice(WrappedDataset data, WrappedPeriod period)
    {
        Data = data;
        Period = period;

        Messages = Between(data.Messages, period.FromUtc, period.ToUtc);
        Chat = [.. Messages.Where(m => !m.ToBot)];
        ByAuthor = Messages.GroupBy(m => m.AuthorId).ToDictionary(g => g.Key, g => g.ToList());

        Reactions = [.. data.Reactions.Where(r => period.Contains(r.Message.CreatedAtUtc))];
        ReactionsByMessage = Reactions.ToLookup(r => r.Message.Id);
        ReactionsByReactor = Reactions.ToLookup(r => r.ReactorId);
        ReactionsByAuthor = Reactions.ToLookup(r => r.Message.AuthorId);

        List<VoiceInterval> voice = [];
        List<VoiceInterval> afk = [];
        foreach (var interval in data.Voice)
        {
            if (interval.EndUtc <= period.FromUtc || interval.StartUtc >= period.ToUtc)
                continue;

            var clipped = interval with
            {
                StartUtc = interval.StartUtc < period.FromUtc ? period.FromUtc : interval.StartUtc,
                EndUtc = interval.EndUtc > period.ToUtc ? period.ToUtc : interval.EndUtc,
            };
            (IsAfkChannel(data.Channels.GetValueOrDefault(interval.ChannelId)) ? afk : voice).Add(clipped);
        }

        Voice = voice;
        AfkVoice = afk;
        Activities = [.. data.Activities.Where(a => period.Contains(a.StartUtc))];
        Memes = [.. data.Memes.Where(m => period.Contains(m.Message.CreatedAtUtc))];

        VoiceSeconds = Voice.GroupBy(v => v.UserId).ToDictionary(g => g.Key, g => g.Sum(v => v.Seconds));
    }

    public WrappedDataset Data { get; }
    public WrappedPeriod Period { get; }

    public IReadOnlyList<WrappedMessage> Messages { get; }

    // The messages said to people: what a conversation, a rally or a run of messages is made of.
    // A command or a question to a bot gets an answer from the bot, which is not in Messages, so
    // two people queueing songs would otherwise look like two people talking.
    public IReadOnlyList<WrappedMessage> Chat { get; }
    public IReadOnlyDictionary<ulong, List<WrappedMessage>> ByAuthor { get; }

    // Reactions on the messages of the period.
    public IReadOnlyList<WrappedReaction> Reactions { get; }
    public ILookup<ulong, WrappedReaction> ReactionsByMessage { get; }
    public ILookup<ulong, WrappedReaction> ReactionsByReactor { get; }
    public ILookup<ulong, WrappedReaction> ReactionsByAuthor { get; }

    // Clipped to the period; the AFK channel apart.
    public IReadOnlyList<VoiceInterval> Voice { get; }
    public IReadOnlyList<VoiceInterval> AfkVoice { get; }
    public IReadOnlyDictionary<ulong, double> VoiceSeconds { get; }

    public IReadOnlyList<ActivitySession> Activities { get; }
    public IReadOnlyList<WrappedMeme> Memes { get; }

    public IReadOnlyList<WrappedMessage> Of(ulong userId) => ByAuthor.GetValueOrDefault(userId) ?? [];

    public int MessageCount(ulong userId) => ByAuthor.TryGetValue(userId, out var list) ? list.Count : 0;

    public WrappedGuildDto Guild => new(Data.GuildId, Data.GuildName, Data.GuildIconHash);

    public WrappedPeriodDto PeriodDto => new(
        Period.Key, Period.Year, Period.IsAllTime && Data.Messages.Count > 0 ? Data.Messages[0].CreatedAtUtc : Period.FromUtc,
        Period.ToUtc, Period.IsComplete, Data.VoiceTrackedFromUtc, Data.PresenceTrackedFromUtc);

    public WrappedMemberDto Member(ulong id) => Data.Users.TryGetValue(id, out var user)
        ? new WrappedMemberDto(id, user.DisplayName, user.AvatarHash)
        : new WrappedMemberDto(id, "?", null);

    public string ChannelName(ulong id) => Data.Channels.TryGetValue(id, out var channel) ? channel.Name : "?";

    public static WrappedEmoteDto Emote(WrappedEmote emote) => new(emote.Name, emote.Id, emote.IsAnimated);

    // Deleted messages and NSFW channels are never quoted. (Hidden channels are not loaded at all.)
    public bool Quotable(WrappedMessage message) =>
        !message.IsDeleted && !(Data.Channels.TryGetValue(message.SourceChannelId, out var channel) && channel.IsNsfw);

    public WrappedQuoteDto? Quote(WrappedMessage message)
    {
        if (!Quotable(message))
            return null;

        var reactions = Data.Reactions.Count == 0 ? [] : ReactionsOn(message);
        return new WrappedQuoteDto(
            message.Id,
            message.SourceChannelId,
            ChannelName(message.ChannelId),
            Member(message.AuthorId),
            message.CreatedAtUtc,
            Render(message.Content),
            message.HasAttachments,
            Data.MemeByMessageId.TryGetValue(message.Id, out var meme) ? meme.AttachmentId : null,
            reactions.Select(r => r.ReactorId).Distinct().Count(),
            [.. reactions.GroupBy(r => r.Emote.Key)
                .Select(g => new WrappedEmoteCountDto(Emote(g.First().Emote), g.Count()))
                .OrderByDescending(e => e.Count)
                .ThenBy(e => e.Emote.Name, StringComparer.Ordinal)
                .Take(6)]);
    }

    // Reactions on any message, also one outside the period (a quote of an old first message).
    public IReadOnlyList<WrappedReaction> ReactionsOn(WrappedMessage message) =>
        Period.Contains(message.CreatedAtUtc)
            ? [.. ReactionsByMessage[message.Id]]
            : Data.ReactionsByMessageId.TryGetValue(message.Id, out var list) ? list : [];

    // Mentions, channel links and custom emotes as text a slide can show.
    public string Render(string content)
    {
        var text = UserMention().Replace(content, m =>
            ulong.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Data.Users.TryGetValue(id, out var user)
                ? "@" + user.DisplayName
                : "@ktoś");
        text = ChannelMention().Replace(text, m =>
            ulong.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Data.Channels.TryGetValue(id, out var channel)
                ? "#" + channel.Name
                : "#kanał");
        text = RoleMention().Replace(text, "@rola");
        text = CustomEmote().Replace(text, ":$1:");
        text = Timestamp().Replace(text, string.Empty);
        return text.Trim();
    }

    // 1-based place of a value among the positive values, highest first. 0 = not ranked.
    public static int Rank<TKey>(IReadOnlyDictionary<TKey, double> values, TKey key)
        where TKey : notnull
    {
        if (!values.TryGetValue(key, out var own) || own <= 0)
            return 0;

        return 1 + values.Values.Count(v => v > own);
    }

    public static string LocalStamp(DateTime utc) =>
        WrappedPeriod.ToLocal(utc).ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    public static string DayStamp(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static double Hours(double seconds) => Math.Round(seconds / 3600, 1);

    public static double Median(List<double> values)
    {
        if (values.Count == 0)
            return 0;

        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
    }

    // FNV-1a: an order that looks shuffled but is the same on every run and every machine
    // (string.GetHashCode is neither).
    public static uint Hash(string text)
    {
        var hash = 2166136261;
        foreach (var c in text)
        {
            hash ^= c;
            hash *= 16777619;
        }

        return hash;
    }

    public static double Share(double part, double whole) => whole <= 0 ? 0 : Math.Round(part / whole, 4);

    // The messages with from <= CreatedAtUtc < to, out of a list sorted by time.
    public static List<WrappedMessage> Between(IReadOnlyList<WrappedMessage> sorted, DateTime fromUtc, DateTime toUtc)
    {
        var start = LowerBound(sorted, fromUtc);
        var end = LowerBound(sorted, toUtc);
        List<WrappedMessage> slice = new(end - start);
        for (var i = start; i < end; i++)
            slice.Add(sorted[i]);
        return slice;
    }

    private static int LowerBound(IReadOnlyList<WrappedMessage> sorted, DateTime utc)
    {
        int low = 0, high = sorted.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (sorted[middle].CreatedAtUtc < utc)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    [GeneratedRegex(@"<@!?(\d+)>")]
    private static partial Regex UserMention();

    [GeneratedRegex(@"<#(\d+)>")]
    private static partial Regex ChannelMention();

    [GeneratedRegex(@"<@&\d+>")]
    private static partial Regex RoleMention();

    [GeneratedRegex(@"<a?:(\w+):\d+>")]
    private static partial Regex CustomEmote();

    [GeneratedRegex(@"<t:\d+(?::\w)?>")]
    private static partial Regex Timestamp();
}
