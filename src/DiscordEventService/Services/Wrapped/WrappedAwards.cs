using System.Globalization;
using DiscordEventService.Dtos;
using static DiscordEventService.Services.Wrapped.WrappedPolish;

namespace DiscordEventService.Services.Wrapped;

// One title per active member, and no title twice. Every award is a kind of person, not a
// place on a list: it goes to whoever fits it best among the people still without one, and
// only to somebody in the top three of its measure. Nobody is told what they lack.
// Titles and reasons are the final Polish text: nouns and present tense only, so that no
// sentence has to guess anybody's grammatical gender.
internal sealed class WrappedAwards
{
    // How many awards of one parametric family ("Wójt #...", "Patron ...", "Rezydent ...") a gala holds.
    private const int MaxPerFamily = 3;

    private static readonly string[] Nouns =
        ["Radar", "Metronom", "Satelita", "Sejsmograf", "Kompas", "Barometr", "Peryskop", "Telegraf", "Megafon", "Zegar", "Budzik", "Kalendarz"];

    // For the people who are here for the voice, and for the ones who only react.
    private static readonly string[] VoiceTitles = ["Głos z Offu", "Głos zza Kadru", "Stały Słuchacz", "Mikrofon Dyżurny", "Głos w Słuchawkach"];
    private static readonly string[] FanTitles = ["Cichy Kibic", "Loża Szyderców", "Wierna Widownia", "Pierwszy Rząd", "Kibic z Trybun", "Stały Bywalec"];

    private readonly WrappedSlice _slice;
    private readonly WrappedDataset _data;
    private readonly WrappedMessageStats _messages;
    private readonly WrappedTextStats _text;
    private readonly WrappedSocialStats _social;
    private readonly WrappedVoiceStats _voice;
    private readonly WrappedActivityStats _activity;
    private readonly WrappedExtrasStats _extras;
    private readonly Lazy<Dictionary<ulong, WrappedAwardDto>> _awards;

    public WrappedAwards(
        WrappedSlice slice, WrappedMessageStats messages, WrappedTextStats text, WrappedSocialStats social,
        WrappedVoiceStats voice, WrappedActivityStats activity, WrappedExtrasStats extras)
    {
        _slice = slice;
        _data = slice.Data;
        _messages = messages;
        _text = text;
        _social = social;
        _voice = voice;
        _activity = activity;
        _extras = extras;
        _awards = new(Assign);
    }

    // The gala: the rarest first.
    public IReadOnlyList<WrappedAwardDto> All =>
        [.. _awards.Value.Values
            .OrderBy(a => a.Rarity switch { "legendary" => 0, "epic" => 1, _ => 2 })
            .ThenBy(a => a.Title, StringComparer.Ordinal)
            .ThenBy(a => a.Member.Id)];

    public WrappedAwardDto? Of(ulong userId) => _awards.Value.GetValueOrDefault(userId);

    // For whoever was around too little for a title: a seat in the audience, so that every story
    // ends with a card. It is no award: the gala and the list of members never show it.
    public WrappedAwardDto Ticket(ulong userId)
    {
        var seat = WrappedSlice.Hash(userId.ToString(CultureInfo.InvariantCulture));
        var messages = _slice.Of(userId).Count;
        var voice = WrappedSlice.Hours(_slice.VoiceSeconds.GetValueOrDefault(userId));
        var given = _social.ReactionProfile(userId).Given;
        var seen = messages > 0 ? $"{Count(messages, "wiadomość", "wiadomości", "wiadomości")}, reszta to patrzenie."
            : voice >= 1 ? $"{Hours(voice)} na głosowym i ani słowa na piśmie."
            : given > 0 ? $"{Count(given, "rozdana reakcja", "rozdane reakcje", "rozdanych reakcji")} i ani jednej wiadomości."
            : "Bez słowa, ale obecność odnotowana.";
        return new WrappedAwardDto(
            "bilet", "Bilet na Widownię", $"Rząd {(seat % 12) + 1}, miejsce {(seat / 12 % 24) + 1}. {seen}", "common", "🎟️", _slice.Member(userId));
    }

    private Dictionary<ulong, WrappedAwardDto> Assign()
    {
        var profiles = _social.Everyone.Order()
            .Select(Measure)
            .Where(p => p.Messages >= 20 || p.VoiceHours >= 5 || p.Reactions.Given >= 30)
            .ToList();

        List<(Definition Award, Profile Winner, Entry Entry, int Rank, double Score)> candidates = [];
        foreach (var award in Catalog(profiles))
        {
            var entries = profiles
                .Select(p => (Profile: p, Entry: award.Measure(p)))
                .Where(e => e.Entry is not null)
                .OrderByDescending(e => e.Entry!.Value).ThenBy(e => e.Profile.Id)
                .ToList();
            if (entries.Count == 0)
                continue;

            var mean = entries.Average(e => e.Entry!.Value);
            var deviation = Math.Sqrt(entries.Average(e => Math.Pow(e.Entry!.Value - mean, 2)));
            for (var rank = 0; rank < Math.Min(entries.Count, award.Superlative ? 1 : 3); rank++)
            {
                // How far ahead of the field the member is; a field of one is taken at face value.
                var ahead = deviation > 0 ? Math.Clamp((entries[rank].Entry!.Value - mean) / deviation, 0, 3) : 1.5;
                candidates.Add((award, entries[rank].Profile, entries[rank].Entry!, rank + 1, award.Tier + (ahead / 3) - (0.6 * rank)));
            }
        }

        Dictionary<ulong, WrappedAwardDto> awards = [];
        HashSet<string> taken = [];
        HashSet<ulong> channels = [];
        Dictionary<string, int> families = [];
        foreach (var (award, winner, entry, rank, _) in candidates
            .OrderByDescending(c => c.Score).ThenBy(c => c.Award.Key, StringComparer.Ordinal).ThenBy(c => c.Winner.Id))
        {
            // "Rezydent" of one game after another would turn the gala into a list of games.
            var family = award.Key.Split(':')[0];
            if (awards.ContainsKey(winner.Id) || taken.Contains(award.Key) || families.GetValueOrDefault(family) >= MaxPerFamily)
                continue;

            taken.Add(award.Key);
            families[family] = families.GetValueOrDefault(family) + 1;

            if (award.ChannelId is { } channel)
                channels.Add(channel);

            // A main prize is legendary in the hands of its best fit and epic one step down;
            // a habit is epic for the one who has it most; a curiosity is always rare.
            var rarity = award.Tier >= 3 ? (rank == 1 ? "legendary" : "epic") : award.Tier == 2 && rank == 1 ? "epic" : "rare";
            awards[winner.Id] = new WrappedAwardDto(
                family, award.Title, entry.Reason, rarity, award.Emoji, _slice.Member(winner.Id),
                award.Emote is { } emote ? new WrappedEmoteDto(emote.Name, emote.Id, emote.IsAnimated) : null);
        }

        HashSet<string> titles = [.. awards.Values.Select(a => a.Title)];
        foreach (var profile in profiles.Where(p => !awards.ContainsKey(p.Id)).OrderByDescending(p => p.Messages).ThenBy(p => p.Id))
            awards[profile.Id] = Fallback(profile, channels, titles);

        return awards;
    }

    // For whoever fits no award better than somebody else: their own corner of the server, or
    // the hour they can be set a clock by. Unique like every other title.
    private WrappedAwardDto Fallback(Profile profile, HashSet<ulong> channels, HashSet<string> titles)
    {
        var member = _slice.Member(profile.Id);
        if (profile.Messages < 20)
        {
            // Here for the voice or for the reactions, not for the typing.
            return profile.VoiceHours >= 5
                ? new WrappedAwardDto(
                    "glos", Unique(VoiceTitles, profile.Id, titles, n => $"Głosowy {n}"),
                    $"{Hours(profile.VoiceHours)} na kanałach głosowych. Mówi, nie pisze.", "rare", "🎙️", member)
                : new WrappedAwardDto(
                    "kibic", Unique(FanTitles, profile.Id, titles, n => $"Trybuna: {n}"),
                    $"{Count(profile.Reactions.Given, "rozdana reakcja", "rozdane reakcje", "rozdanych reakcji")}. Czyta wszystko, komentuje emotką.",
                    "rare", "👀", member);
        }

        var own = _slice.Of(profile.Id);
        var totals = _slice.Messages.GroupBy(m => m.ChannelId).ToDictionary(g => g.Key, g => g.Count());
        var corner = own.GroupBy(m => m.ChannelId)
            .Where(g => g.Count() >= 10 && !channels.Contains(g.Key))
            .Select(g => (g.Key, Count: g.Count(), Share: WrappedSlice.Share(g.Count(), totals[g.Key])))
            .OrderByDescending(c => c.Share).ThenBy(c => c.Key)
            .FirstOrDefault();
        if (corner.Count > 0 && titles.Add($"Ambasador {ChannelLabel(corner.Key)}"))
        {
            channels.Add(corner.Key);
            return new WrappedAwardDto(
                "ambasador", $"Ambasador {ChannelLabel(corner.Key)}",
                $"{Count(corner.Count, "wiadomość", "wiadomości", "wiadomości")} na {ChannelLabel(corner.Key)}. Placówka działa bez zarzutu.",
                "rare", "🧭", member);
        }

        var hour = Array.IndexOf(profile.Hours, profile.Hours.Max());
        var adjective = profile.Weekend >= 0.5 * profile.Messages ? "Weekendowy"
            : hour < 5 ? "Nocny"
            : hour < 11 ? "Poranny"
            : hour < 16 ? "Popołudniowy"
            : hour < 22 ? "Wieczorny"
            : "Późny";
        return new WrappedAwardDto(
            "zegar", Unique([], profile.Id, titles, n => $"{adjective} {n}"),
            $"Najwięcej wiadomości o {hour}:00, razem {Number(profile.Hours[hour])}. Można nastawiać zegarki.",
            "rare", "🕰️", member);
    }

    // The first free preferred title, or the first free "adjective noun"; the nouns start at a place that
    // depends on the member, so two people do not walk the list the same way.
    private static string Unique(string[] preferred, ulong userId, HashSet<string> titles, Func<string, string> compose)
    {
        foreach (var title in preferred)
        {
            if (titles.Add(title))
                return title;
        }

        var start = (int)(WrappedSlice.Hash(userId.ToString(CultureInfo.InvariantCulture)) % (uint)Nouns.Length);
        for (var i = 0; i < Nouns.Length; i++)
        {
            var title = compose(Nouns[(start + i) % Nouns.Length]);
            if (titles.Add(title))
                return title;
        }

        // More people than nouns: number the last one. A server this size never gets here.
        for (var n = 2; ; n++)
        {
            var title = $"{compose(Nouns[start])} {n}";
            if (titles.Add(title))
                return title;
        }
    }

    private List<Definition> Catalog(List<Profile> profiles)
    {
        var allTime = _slice.Period.IsAllTime;
        var everyone = _social.Everyone.Count;
        List<Definition> awards =
        [
            new("gadula", allTime ? "Gaduła Wszech Czasów" : "Gaduła Roku", "💬", 4, true, p => p.Messages >= 200
                ? new(p.Messages, $"{Count(p.Messages, "wiadomość", "wiadomości", "wiadomości")}. Nikt nie pisze więcej.") : null),
            new("lokator", "Lokator Głosowego", "🎧", 3, false, p => p.VoiceHours >= 20
                ? new(p.VoiceHours, $"{Hours(p.VoiceHours)} na kanałach głosowych. Czynsz dalej nieopłacony.") : null),
            new("standup", "Stand-uper", "🎤", 3, false, p => p.Messages >= 50 && p.Reactions.Laughed >= 10
                ? new(p.Reactions.Laughed / (p.Messages + 20.0), $"{Count(p.Reactions.Laughed, "wiadomość nagrodzona", "wiadomości nagrodzone", "wiadomości nagrodzonych")} śmiechem. Bilety na występ już w sprzedaży.") : null),
            new("dusza", "Dusza Towarzystwa", "🫶", 3, false, p => p.Reach >= 5
                ? new(p.Reach + (p.Messages / 1e7), $"Kontakt z {Number(p.Reach)} z {Number(everyone - 1)} osób na serwerze. Z każdym słowo, z każdym reakcja.") : null),
            new("memy", "Hurtownia Memów", "🖼️", 3, false, p => p.Memes >= 20
                ? new(p.Memes, $"{Count(p.Memes, "mem", "memy", "memów")}. Dostawy niemal codziennie.") : null),

            new("nocny", "Nocny Marek", "🦉", 2, false, p => p.Messages >= 100 && p.Night >= 20 && p.Night >= 0.10 * p.Messages
                ? new(Ratio(p.Night, p.Messages), $"{Percent(Ratio(p.Night, p.Messages))} wiadomości między północą a piątą rano. Sen jest dla słabych.") : null),
            new("etat", "Etatowiec", "💼", 2, false, p => p.Messages >= 100 && p.Work >= 0.45 * p.Messages
                ? new(Ratio(p.Work, p.Messages), $"{Percent(Ratio(p.Work, p.Messages))} wiadomości w godzinach pracy. Szef na pewno nie patrzy.") : null),
            new("weekend", "Weekendowy Wojownik", "🛋️", 2, false, p => p.Messages >= 100 && p.Weekend >= 0.40 * p.Messages
                ? new(Ratio(p.Weekend, p.Messages), $"{Percent(Ratio(p.Weekend, p.Messages))} wiadomości w weekendy. W tygodniu cisza, w sobotę ogień.") : null),
            new("frekwencja", "Żelazna Frekwencja", "📅", 2, false, p => p.ActiveDays >= 60
                ? new(p.ActiveDays, $"{Count(p.ActiveDays, "dzień", "dni", "dni")} z przynajmniej jedną wiadomością. Obecność jak w dzienniku.") : null),
            new("seria", "Seria Bez Końca", "🔥", 2, false, p => p.Streak >= 7
                ? new(p.Streak, $"{Count(p.Streak, "dzień", "dni", "dni")} z rzędu bez ani jednej przerwy.") : null),
            new("xd", "Minister " + FactionName(profiles, null), "😂", 2, false, p => p.LaughMessages >= 30 && p.LaughRate >= 0.10
                ? new(p.LaughRate, $"Śmiech w {Percent(p.LaughRate)} wiadomości, najczęściej „{FactionName(profiles, p)}”.") : null),
            new("mieso", "Hurtownia Mięsa", "🥩", 2, false, p => p.SwearMessages >= 20
                ? new(p.SwearRate, $"Przekleństwo w {Decimal(p.SwearRate)} na 100 wiadomości. Mięso lata na lewo i prawo.") : null),
            new("ogonki", "Strażnik Ogonków", "✍️", 2, false, p => p.DiacriticShare >= 0.95
                ? new(p.DiacriticShare.Value + (p.TextMessages / 1e7), $"{Percent(p.DiacriticShare.Value)} słów z ogonkami tam, gdzie trzeba. Polonistka byłaby dumna.") : null),
            new("nokia", "Nokia 3310", "📟", 2, false, p => p.DiacriticShare <= 0.10
                ? new(-p.DiacriticShare.Value, $"Ogonki tylko w {Percent(p.DiacriticShare.Value)} przypadków. Jak SMS z 2004 roku.") : null),
            new("karabin", "Karabin Maszynowy", "🔫", 2, false, p => p.TextMessages >= 100 && p.MeanRun >= 2.0
                ? new(p.MeanRun, $"Średnio {Decimal(p.MeanRun)} wiadomości pod rząd, zanim ktokolwiek zdąży odpisać.") : null),
            new("esej", "Encyklopedia", "📚", 2, false, p => p.TextMessages >= 100 && p.MedianLength >= 60
                ? new(p.MedianLength, $"Typowa wiadomość ma {Count(p.MedianLength, "znak", "znaki", "znaków")}. To już nie czat, to felietony.") : null),
            new("publika", "Najlepsza Publiczność", "👏", 2, false, p => p.Reactions.Given >= 100
                ? new(p.Reactions.Given, $"{Count(p.Reactions.Given, "rozdana reakcja", "rozdane reakcje", "rozdanych reakcji")}. Żaden żart nie zostaje bez odzewu.") : null),
            new("magnes", "Magnes na Reakcje", "🧲", 2, false, p => p.Messages >= 100 && p.Reactions.Received >= 0.5 * p.Messages
                ? new(Ratio(p.Reactions.Received, p.Messages), $"{Decimal(Ratio(p.Reactions.Received, p.Messages))} reakcji na każdą wiadomość. Reszta może się uczyć.") : null),
            new("wodzirej", "Wodzirej", "🎉", 2, false, p => p.Started >= 20
                ? new(p.Started, $"{Count(p.Started, "rozmowa zaczęta", "rozmowy zaczęte", "rozmów zaczętych")} i podjętych przez innych. Cisza nie ma tu szans.") : null),
            new("gospodarz", "Gospodarz", "🚪", 2, false, p => p.Voice is { Opened: >= 10 } voice
                ? new(voice.Opened, $"{Count(voice.Opened, "raz", "razy", "razy")} pierwsza osoba na kanale głosowym, zanim przyszła reszta.") : null),
            new("dj", "Radiowęzeł", "📻", 2, false, p => p.ListeningHours >= 20
                ? new(p.ListeningHours, $"{Hours(p.ListeningHours)} ze Spotify w tle. Serwer ma własną stację.") : null),
            new("zaklinacz", "Zaklinacz Wojtusia", "🤖", 2, false, p => p.Quirks.BotQuestions >= 10
                ? new(p.Quirks.BotQuestions, $"{Count(p.Quirks.BotQuestions, "pytanie", "pytania", "pytań")} do Wojtusia. Ktoś mnie tu jednak lubi.") : null),
            new("kamien", "Kamień Węgielny", "🏛️", 2, true, p => p.Messages >= 30 && p.FirstEver is { } first
                ? new(-first.Ticks, $"Na serwerze od {WrappedPeriod.ToLocal(first).Year} roku. Pamięta czasy sprzed większości z was.") : null),
            new("swieza", "Świeża Krew", "🌱", 2, true, p => !allTime && p.Debut && p.Messages >= 30
                ? new(p.Messages, $"Debiut w tym roku i od razu {Count(p.Messages, "wiadomość", "wiadomości", "wiadomości")}.") : null),

            new("ranny", "Ranny Ptaszek", "🐦", 1, false, p => p.Early >= 15 && p.Early >= 0.05 * p.Messages
                ? new(Ratio(p.Early, p.Messages), $"{Count(p.Early, "wiadomość", "wiadomości", "wiadomości")} przed ósmą rano. Kto rano wstaje, ten pisze.") : null),
            new("kometa", "Kometa", "☄️", 1, false, p => p.Messages >= 60 && p.ActiveDays >= 4 && p.TopDaysShare >= 0.35
                ? new(p.TopDaysShare, $"{Percent(p.TopDaysShare)} wszystkich wiadomości w trzy dni. Wpada, robi zamieszanie, znika.") : null),
            new("deficyt", "Towar Deficytowy", "💎", 1, false, p => p.Messages is >= 20 and <= 150 && p.Reactions.Received >= 15
                ? new(p.Reactions.Received / (p.Messages + 5.0), $"Mało wiadomości, dużo reakcji: {Decimal(Ratio(p.Reactions.Received, p.Messages))} na każdą. Rzadko, ale celnie.") : null),
            new("powrot", "Wielki Powrót", "🔄", 1, false, p => p.Messages >= 30 && p.ComebackGap >= 180
                ? new(p.ComebackGap.Value, $"Powrót po {Count(p.ComebackGap.Value, "dniu", "dniach", "dniach")} ciszy. Serwer tęsknił.") : null),
            new("czysty", "Kryształowy Słownik", "✨", 1, false, p => p.SwearTextMessages >= 300 && p.SwearRate <= 0.5
                ? new(-p.SwearRate + (p.SwearTextMessages / 1e7), p.SwearMessages == 0
                    ? $"Ani jednego przekleństwa na {Count(p.SwearTextMessages, "wiadomość", "wiadomości", "wiadomości")}. Jak to w ogóle możliwe?"
                    : $"Tylko {Count(p.SwearMessages, "przekleństwo", "przekleństwa", "przekleństw")} na {Count(p.SwearTextMessages, "wiadomość", "wiadomości", "wiadomości")}.") : null),
            new("telegraf", "Telegraf", "📠", 1, false, p => p.TextMessages >= 150 && p.MedianLength is > 0 and <= 12
                ? new(-p.MedianLength, $"Typowa wiadomość ma {Count(p.MedianLength, "znak", "znaki", "znaków")}. Krótko, zwięźle, na temat.") : null),
            new("caps", "CAPS LOCK", "🔊", 1, false, p => p.Caps >= 15 && p.Caps >= 0.03 * p.TextMessages
                ? new(p.Caps, $"{Count(p.Caps, "wiadomość", "wiadomości", "wiadomości")} WIELKIMI LITERAMI. Słychać aż tutaj.") : null),
            new("slownik", "Chodzący Słownik", "📖", 1, false, p => p.TextMessages >= 300
                ? new(p.Vocabulary / Math.Sqrt(p.TextMessages), $"{Count(p.Vocabulary, "różne słowo", "różne słowa", "różnych słów")}. Słownik języka polskiego może się schować.") : null),
            new("pytania", "Znak Zapytania", "❓", 1, false, p => p.Messages >= 100 && p.Questions >= 0.12 * p.Messages
                ? new(Ratio(p.Questions, p.Messages), $"{Percent(Ratio(p.Questions, p.Messages))} wiadomości kończy się pytajnikiem. Dlaczego? No właśnie.") : null),
            new("refleks", "Najszybszy Palec", "⚡", 1, false, p => p.Reactions.MedianSeconds is <= 120
                ? new(-p.Reactions.MedianSeconds.Value, $"Reakcja zwykle {Count((long)Math.Round(p.Reactions.MedianSeconds.Value), "sekundę", "sekundy", "sekund")} po wiadomości. Szybciej niż powiadomienie.") : null),
            new("pierwszy", "Pierwsza Reakcja", "🥇", 1, false, p => p.Reactions.First >= 15
                ? new(p.Reactions.First, $"{Count(p.Reactions.First, "raz", "razy", "razy")} pierwsza reakcja pod cudzą wiadomością.") : null),
            new("ostatnie", "Ostatnie Słowo", "🎬", 1, false, p => p.LastWords >= 20
                ? new(p.LastWords, $"{Count(p.LastWords, "rozmowa zakończona", "rozmowy zakończone", "rozmów zakończonych")} własną wiadomością. Ktoś musi.") : null),
            new("bok", "Biuro Obsługi", "📞", 1, false, p => p.Replies >= 30
                ? new(p.Replies, $"{Count(p.Replies, "odpowiedź", "odpowiedzi", "odpowiedzi")} na cudze wiadomości. Żadne pytanie nie zostaje bez echa.") : null),
            new("megafon", "Megafon", "📣", 1, false, p => p.Quirks.MentionsGiven >= 20
                ? new(p.Quirks.MentionsGiven, $"{Count(p.Quirks.MentionsGiven, "oznaczenie", "oznaczenia", "oznaczeń")} innych osób. Kto ma wiedzieć, ten wie.") : null),
            new("swiatlo", "Gasi Światło", "💡", 1, false, p => p.Voice is { Closed: >= 10 } voice
                ? new(voice.Closed, $"{Count(voice.Closed, "raz", "razy", "razy")} ostatnia osoba na kanale głosowym.") : null),
            new("cichociemny", "Cichociemny", "🤫", 1, false, p => p.Voice is { SharedHours: >= 10, MutedShare: >= 0.5 } voice
                ? new(voice.MutedShare, $"{Percent(voice.MutedShare)} czasu wśród ludzi z wyciszonym mikrofonem. Słucha, analizuje, milczy.") : null),
            new("streamer", "Dyrektor Programowy", "📺", 1, false, p => p.Voice is { StreamingHours: >= 5 } voice
                ? new(voice.StreamingHours, $"{Hours(voice.StreamingHours)} nadawania ekranu. Ramówka wypełniona.") : null),
            new("nocnazmiana", "Nocna Zmiana", "🌙", 1, false, p => p.Voice is { NightHours: >= 10 } voice
                ? new(voice.NightHours, $"{Hours(voice.NightHours)} na głosowym między północą a piątą rano.") : null),
            new("biblioteka", "Biblioteka Gier", "🕹️", 1, false, p => p.Games >= 8
                ? new(p.Games, $"{Count(p.Games, "gra", "gry", "gier")} na koncie. Kupka wstydu rośnie.") : null),
            new("recykling", "Recykling", "♻️", 1, false, p => p.Reposts >= 5
                ? new(p.Reposts, $"{Count(p.Reposts, "mem, który", "memy, które", "memów, które")} serwer już kiedyś widział. Klasyka się nie starzeje.") : null),
            new("korekta", "Wieczna Korekta", "✏️", 1, false, p => p.Quirks.Edits >= 20
                ? new(p.Quirks.Edits, $"{Count(p.Quirks.Edits, "edycja", "edycje", "edycji")}. Pierwsza wersja to zawsze tylko szkic.") : null),
            new("kropki", "Trzy Kropki", "💭", 1, false, p => p.Quirks.Typing is { Ghosts: >= 10 } typing
                ? new(typing.Ghosts, $"{Count(typing.Ghosts, "raz", "razy", "razy")} „pisze…” i żadnej wiadomości. Napięcie rośnie.") : null),
            new("archeolog", "Archeolog", "⛏️", 1, false, p => p.Quirks.OldReactions >= 5
                ? new(p.Quirks.OldReactions, $"{Count(p.Quirks.OldReactions, "reakcja", "reakcje", "reakcji")} pod wiadomościami sprzed ponad roku. Wykopaliska trwają.") : null),
            new("kameleon", "Kameleon", "🦎", 1, false, p => p.Quirks.NameChanges >= 3
                ? new(p.Quirks.NameChanges, $"{Count(p.Quirks.NameChanges, "zmiana", "zmiany", "zmian")} nicku. Kto to w ogóle jest?") : null),
        ];

        // A channel that is mostly one person's.
        foreach (var channel in _slice.Messages.GroupBy(m => m.ChannelId).Where(g => g.Count() >= 100))
        {
            var counts = channel.GroupBy(m => m.AuthorId).ToDictionary(g => g.Key, g => g.Count());
            var total = channel.Count();
            var name = ChannelLabel(channel.Key);
            awards.Add(new Definition($"wojt:{channel.Key}", $"Wójt {name}", "🏘️", 2, true, p =>
                counts.TryGetValue(p.Id, out var own) && own >= 50 && own >= 0.35 * total
                    ? new(Ratio(own, total), $"{Percent(Ratio(own, total))} wszystkich wiadomości na {name}. Gmina w dobrych rękach.")
                    : null)
            { ChannelId = channel.Key });
        }

        // An emote that is mostly one person's.
        foreach (var emote in _slice.Reactions.Where(r => !r.IsSelf).GroupBy(r => r.Emote.Key).Where(g => g.Count() >= 30))
        {
            var counts = emote.GroupBy(r => r.ReactorId).ToDictionary(g => g.Key, g => g.Count());
            var total = emote.Count();
            // A custom emote is named in the title and drawn next to it, so the reason does not
            // spell ":name:" out: on a slide that reads like a template nobody filled in.
            var sample = emote.First().Emote;
            var which = sample.Id is null ? sample.Name : "tej emotki";
            awards.Add(new Definition($"patron:{emote.Key}", $"Patron {sample.Name}", sample.Id is null ? sample.Name : "🏅", 2, true, p =>
                counts.TryGetValue(p.Id, out var own) && own >= 15 && own >= 0.4 * total
                    ? new(Ratio(own, total), $"{Number(own)} z {Number(total)} użyć {which} to jedna osoba.")
                    : null)
            { Emote = sample.Id is null ? null : sample });
        }

        // A game that is mostly one person's.
        foreach (var game in profiles.Where(p => p.Game is not null && p.GameHours >= 20 && p.GameShare >= 0.5).GroupBy(p => p.Game!))
        {
            awards.Add(new Definition($"rezydent:{game.Key}", $"Rezydent {game.Key}", "🎮", 1, true, p =>
                p.Game == game.Key && p.GameHours >= 20 && p.GameShare >= 0.5
                    ? new(p.GameHours, p.GamePlayers <= 1
                        ? $"{Hours(p.GameHours)} w {game.Key}. Nikt inny na serwerze tego nie rusza."
                        : $"{Hours(p.GameHours)} w {game.Key}, czyli {Percent(p.GameShare)} wszystkich godzin serwera w tej grze.")
                    : null));
        }

        return awards;
    }

    // "xD", "haha": the faction of one member, or of the whole server for the title itself.
    private static string FactionName(List<Profile> profiles, Profile? profile)
    {
        var faction = profile?.Faction ?? profiles
            .Where(p => p.Faction is not null)
            .GroupBy(p => p.Faction!)
            .OrderByDescending(g => g.Sum(p => p.LaughMessages)).ThenBy(g => g.Key, StringComparer.Ordinal)
            .FirstOrDefault()?.Key;
        return faction switch
        {
            null or "emoji" or "emoticon" => profile is null ? "Śmiechu" : "😂",
            "beka" => profile is null ? "Beki" : "beka",
            _ => faction,
        };
    }

    private static double Ratio(double part, double whole) => whole <= 0 ? 0 : part / whole;

    // "#memes", and "🔊 Gramy" for the chat of a voice channel, the way Discord lists them.
    private string ChannelLabel(ulong channelId) =>
        _data.Channels.TryGetValue(channelId, out var channel) && channel.IsVoice ? $"🔊 {channel.Name}" : $"#{_slice.ChannelName(channelId)}";

    private Profile Measure(ulong userId)
    {
        var messages = _slice.Of(userId);
        var all = _data.AllOf(userId);
        var hours = new int[24];
        int weekend = 0, work = 0;
        foreach (var message in messages)
        {
            hours[message.Local.Hour]++;
            var free = message.Local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            if (free) weekend++;
            else if (message.Local.Hour is >= 8 and < 16) work++;
        }

        var days = messages.GroupBy(m => m.Day).Select(g => g.Count()).OrderDescending().ToList();
        var streak = _messages.Streak(userId);
        var laugh = _text.LaughProfile(userId);
        var swears = _text.SwearProfile(userId);
        var style = _text.StyleProfile(userId);
        var conversations = _social.ConversationProfile(userId);
        var game = _activity.GameProfile(userId);
        return new Profile
        {
            Id = userId,
            Messages = messages.Count,
            Hours = hours,
            Night = hours.Take(5).Sum(),
            Early = hours.Skip(5).Take(3).Sum(),
            Weekend = weekend,
            Work = work,
            ActiveDays = days.Count,
            TopDaysShare = Ratio(days.Take(3).Sum(), messages.Count),
            Streak = streak?.LongestStreakDays ?? 0,
            ComebackGap = streak?.ComebackGapDays,
            Questions = messages.Count(m => m.Text.Plain.EndsWith('?')),
            FirstEver = all.Count > 0 ? all[0].CreatedAtUtc : null,
            Debut = all.Count > 0 && _slice.Period.Contains(all[0].CreatedAtUtc),
            Faction = laugh.Faction,
            LaughMessages = laugh.Messages,
            LaughRate = laugh.Rate,
            SwearMessages = swears.Messages,
            SwearRate = swears.Per100,
            SwearTextMessages = swears.TextMessages,
            DiacriticShare = _text.DiacriticShare(userId),
            TextMessages = style.TextMessages,
            MedianLength = style.MedianLength,
            MeanRun = style.MeanRun,
            Caps = style.Caps,
            Vocabulary = _text.Vocabulary(userId),
            Reactions = _social.ReactionProfile(userId),
            Reach = _social.Reach(userId),
            Started = conversations.Started,
            LastWords = conversations.LastWords,
            Replies = _social.RepliesGiven(userId),
            Voice = _voice.Voice(userId),
            VoiceHours = WrappedSlice.Hours(_slice.VoiceSeconds.GetValueOrDefault(userId)),
            Game = game.Game,
            GameHours = game.ActiveHours,
            GameShare = game.ShareOfGame,
            GamePlayers = game.Players,
            Games = game.Games,
            ListeningHours = WrappedSlice.Hours(_activity.ListeningSeconds(userId)),
            Memes = (int)_extras.Posters.GetValueOrDefault(userId),
            Reposts = _extras.Reposts(userId),
            Quirks = _extras.Quirks(userId),
        };
    }

    private sealed record Entry(double Value, string Reason);

    // Tier 3 = a main prize, 2 = a title with a clear habit behind it, 1 = a curiosity.
    // Superlative: only the first of the field may hold it ("the most", "the first").
    private sealed record Definition(string Key, string Title, string Emoji, int Tier, bool Superlative, Func<Profile, Entry?> Measure)
    {
        public ulong? ChannelId { get; init; }

        // The custom emote the award is about: a slide shows its picture, not a medal.
        public WrappedEmote? Emote { get; init; }
    }

    private sealed class Profile
    {
        public required ulong Id { get; init; }
        public required int Messages { get; init; }
        public required int[] Hours { get; init; }
        public required int Night { get; init; }
        public required int Early { get; init; }
        public required int Weekend { get; init; }
        public required int Work { get; init; }
        public required int ActiveDays { get; init; }
        public required double TopDaysShare { get; init; }
        public required int Streak { get; init; }
        public required int? ComebackGap { get; init; }
        public required int Questions { get; init; }
        public required DateTime? FirstEver { get; init; }
        public required bool Debut { get; init; }
        public required string? Faction { get; init; }
        public required int LaughMessages { get; init; }
        public required double LaughRate { get; init; }
        public required int SwearMessages { get; init; }
        public required double SwearRate { get; init; }
        public required int SwearTextMessages { get; init; }
        public required double? DiacriticShare { get; init; }
        public required int TextMessages { get; init; }
        public required int MedianLength { get; init; }
        public required double MeanRun { get; init; }
        public required int Caps { get; init; }
        public required int Vocabulary { get; init; }
        public required (int Given, int Received, int Laughed, double? MedianSeconds, int First) Reactions { get; init; }
        public required int Reach { get; init; }
        public required int Started { get; init; }
        public required int LastWords { get; init; }
        public required int Replies { get; init; }
        public required WrappedVoiceDto? Voice { get; init; }
        public required double VoiceHours { get; init; }
        public required string? Game { get; init; }
        public required double GameHours { get; init; }
        public required double GameShare { get; init; }
        public required int GamePlayers { get; init; }
        public required int Games { get; init; }
        public required double ListeningHours { get; init; }
        public required int Memes { get; init; }
        public required int Reposts { get; init; }
        public required WrappedQuirksDto Quirks { get; init; }
    }
}
