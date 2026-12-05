using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

// The text slides: whose word is whose, how the server laughs, who writes how.
// Everything is counted in messages that contain a thing, never in occurrences (WrappedCorpus).
internal sealed class WrappedTextStats
{
    private const int Seats = 460;

    // Two-sided 5%: below it a difference between one person and the rest may be luck.
    private const double Significant = 1.96;

    // One-sided 5%: the bar for a year that the two-sided one leaves without a single word.
    private const double Leaning = 1.645;

    private static readonly TimeSpan RunBreak = TimeSpan.FromSeconds(120);

    private static readonly string[] TraitNames = ["endDot", "ellipsis", "capsLock", "stretch", "noPunctuation", "exclamation"];

    private static readonly Dictionary<string, string> RootLabels = new()
    {
        ["kurw"] = "kurwa",
        ["chuj"] = "chuj",
        ["pierd"] = "pierdolić",
        ["jeb"] = "jebać",
        ["pizd"] = "pizda",
        ["gown"] = "gówno",
        ["dup"] = "dupa",
        ["fuck"] = "fuck",
    };

    // The first word of a message, folded, and how a slide spells it.
    private static readonly Dictionary<string, string> Greetings = new()
    {
        ["siema"] = "siema",
        ["siemka"] = "siemka",
        ["siemano"] = "siemano",
        ["elo"] = "elo",
        ["eluwina"] = "eluwina",
        ["hej"] = "hej",
        ["hejka"] = "hejka",
        ["hejo"] = "hejo",
        ["czesc"] = "cześć",
        ["cze"] = "cze",
        ["witam"] = "witam",
        ["yo"] = "yo",
        ["jol"] = "joł",
        ["dzien"] = "dzień dobry",
        ["dobry"] = "dobry",
        ["hello"] = "hello",
        ["serwus"] = "serwus",
    };

    // Names are somebody's most typical word for the wrong reason, so they never win one.
    private static readonly string[] FirstNames =
        ("wiktor kuba jakub michal mateusz pawel piotr piotrek tomek tomasz adam bartek bartosz kamil marcin lukasz maciek "
        + "maciej krzysiek krzysztof dawid daniel damian dominik filip szymon patryk przemek rafal robert sebastian seba "
        + "wojtek wojciech wojtus karol konrad hubert igor oskar olek aleksander janek jasiek antek franek staszek grzesiek "
        + "grzegorz marek mariusz darek arek artur norbert mikolaj kacper adrian radek ania anna kasia ola magda marta "
        + "monika natalia julia zuzia asia gosia agata ewa paulina karolina weronika wiktoria iza justyna dominika sylwia "
        + "klaudia patrycja martyna").Split(' ');

    // How the usual spelling of a verb form ends and of next to nothing else: an infinitive, the
    // past tense of "I", "you" and "we", of the "-ąć" verbs ("wziął", "zaczęli") and of the "-ić"
    // and "-yć" ones ("zrobił", "skończyło"), those from the length where "pył" and "tył" are over.
    private static readonly (string Ending, int MinLength)[] VerbEndings =
    [
        ("ć", 0), ("łem", 0), ("łam", 0), ("łeś", 0), ("łaś", 0), ("liśmy", 0), ("łyśmy", 0),
        ("ął", 0), ("ęła", 0), ("ęło", 0), ("ęli", 0), ("ęły", 0),
        ("ił", 5), ("ył", 5), ("iło", 6), ("yło", 6),
    ];

    // The past tense as people type it, with "ł" or without, the longest ending first.
    private static readonly string[] PastEndings = ["lem", "lam", "les", "las", "la", "lo", "li", "ly", "l"];

    // What stands in an infinitive where "robię", "myślę", "liczę" and "widzę" have their "ę".
    private static readonly string[] FirstPersonOf = ["c", "ec", "yc", "iec"];

    // "zrobiliście", "wzięłyśmy": the plural of "you" and "we" in the past tense.
    private static readonly string[] PluralPastEndings = ["liscie", "lyscie", "lismy", "lysmy"];

    // Words that say when, how or how much, and the nouns that stand for anything: no year is
    // "the year of ostatnio". They stay somebody's own words; only a year and a month skip them.
    private static readonly HashSet<string> NotTopics =
    [
        .. ("ostatnio wczoraj jutro zaraz niedlugo dawno niedawno obecnie aktualnie najpierw wreszcie nareszcie ciagle wciaz "
            + "czesto rzadko normalnie dokladnie oczywiscie pewnie niestety akurat praktycznie totalnie kompletnie zupelnie "
            + "calkiem dosyc mega mocno ostro lekko ciezko latwo trudno dlugo krotko pozno wczesnie szybko wolno fajnie super "
            + "slabo ladnie niezle swietnie idealnie ewentualnie koniecznie specjalnie razem wszedzie nigdzie rano wieczorem "
            + "razy dni dzien dnia czas czasu pol nowy nowa nowe nowego nowej nowych pierwszy pierwsza pierwsze drugi druga "
            + "stary stara stare duzy duza duze maly mala male wielki wielka cale rzecz rzeczy sprawa sprawy ludzie ludzi "
            + "osoba osoby nikt wszystkiego wszystkim kazda kazde zalezy wyglada dziala widac slychac kolo strone strony "
            + "koniec poczatek chwile chwila chwili moment momencie tydzien tygodnia tygodniu miesiac miesiaca rok lata "
            + "godzine godziny godzin minut minuty fakt faktycznie sens sensie racja racje pytanie ilosc liczba ciekawe "
            + "samo same sami chetnie chetny chetna chetni chetnych uwaga szalu najbardziej najlepiej najgorzej najwiecej "
            + "najmniej najczesciej")
            .Split(' '),
    ];

    private readonly WrappedSlice _slice;
    private readonly WrappedDataset _data;
    private readonly Lazy<WrappedCorpus> _corpus;
    private readonly Lazy<HashSet<string>> _common;
    private readonly Lazy<List<string>> _nameStems;
    private readonly Lazy<Dictionary<ulong, StyleTally>> _styles;
    private readonly Lazy<Dictionary<ulong, SwearTally>> _swears;
    private readonly Lazy<OgonkiTally> _ogonki;

    public WrappedTextStats(WrappedSlice slice)
    {
        _slice = slice;
        _data = slice.Data;
        _corpus = new(() => slice.Period.IsAllTime ? _data.Corpus : WrappedCorpus.Build(slice.Messages));
        _common = new(() => _data.Corpus.CommonWords());
        _nameStems = new(NameStems);
        _styles = new(Styles);
        _swears = new(() => Swears(slice.Messages));
        _ogonki = new(() => Ogonki(slice.Messages));
    }

    // Said to people and still there: the messages whose text counts.
    private static bool Said(WrappedMessage message) => !message.IsDeleted && !message.ToBot;

    private static bool IsText(WrappedMessage message) => Said(message) && message.Text.Plain.Length > 0;

    // ---- Words ----

    public WrappedWordsDto? Words(ulong userId)
    {
        var scope = _slice.Period.IsAllTime ? "all" : "year";
        var corpus = _corpus.Value;
        IReadOnlyList<WrappedMessage> messages = _slice.Of(userId);
        var signature = Signature(userId, corpus, messages, relaxed: false);
        if (signature.Count == 0 && !_slice.Period.IsAllTime)
        {
            // A quiet year: first a lower bar for the year's own words, then the whole history,
            // which still knows the person.
            signature = Signature(userId, corpus, messages, relaxed: true);
            if (signature.Count == 0)
            {
                var wider = Signature(userId, _data.Corpus, _data.AllOf(userId), relaxed: false);
                if (wider.Count > 0)
                    (signature, scope, corpus, messages) = (wider, "all", _data.Corpus, _data.AllOf(userId));
            }
        }

        var text = messages.Where(WrappedCorpus.Counts).ToList();
        if (text.Count < 30)
            return null;

        var (opener, openerShare) = Opener(text);
        var (echo, echoCount) = Echo(text);
        if (signature.Count == 0 && opener is null && echo is null)
            return null;

        return new WrappedWordsDto(
            scope, signature, corpus.ByAuthor.TryGetValue(userId, out var own) ? own.Count : 0, opener, openerShare, echo, echoCount);
    }

    // How many different words the member used in the period.
    public int Vocabulary(ulong userId) => _corpus.Value.ByAuthor.TryGetValue(userId, out var own) ? own.Count : 0;

    private List<WrappedSignatureWordDto> Signature(
        ulong userId, WrappedCorpus corpus, IReadOnlyList<WrappedMessage> messages, bool relaxed)
    {
        if (!corpus.ByAuthor.TryGetValue(userId, out var own) || corpus.AuthorTotals[userId] < 200)
            return [];

        var ownTotal = corpus.AuthorTotals[userId];
        var otherTotal = corpus.Total - ownTotal;
        if (otherTotal < 500)
            return [];

        // A light writer gets a lower bar, the prior still keeps flukes out.
        var (minMessages, minDays) = relaxed || messages.Count < 300 ? (3, 2) : (4, 3);
        var bar = relaxed ? Leaning : Significant;
        var prior = _data.Corpus;
        var candidates = own
            .Where(w => w.Value >= minMessages && Showable(w.Key))
            .Select(w =>
            {
                var other = corpus.Words[w.Key] - w.Value;
                var z = WrappedCorpus.LogOdds(w.Value, ownTotal, other, otherTotal, prior.Words.GetValueOrDefault(w.Key), prior.Total);
                return (Word: w.Key, Own: w.Value, Other: other, Z: z);
            })
            .Where(c => c.Z >= bar)
            .OrderByDescending(c => c.Z)
            .ThenBy(c => c.Word, StringComparer.Ordinal)
            .Take(40)
            .ToList();
        if (candidates.Count == 0)
            return [];

        var uses = Uses(messages, [.. candidates.Select(c => c.Word)]);
        List<WrappedSignatureWordDto> picked = [];
        HashSet<string> stems = [];
        foreach (var candidate in candidates)
        {
            if (!uses.TryGetValue(candidate.Word, out var use) || use.Days.Count < minDays || IsVerbForm(candidate.Word, use.Display)
                || !stems.Add(WrappedText.Stem(candidate.Word)))
                continue;

            var multiplier = (candidate.Own + 0.5) / (ownTotal + 1) / ((candidate.Other + 0.5) / (otherTotal + 1));
            picked.Add(new WrappedSignatureWordDto(
                use.Display, candidate.Own, Math.Round(Math.Min(multiplier, 99), 1), candidate.Other == 0));
            if (picked.Count == 3)
                break;
        }

        return picked;
    }

    // A word a slide may put a name next to: not one the whole server uses anyway.
    private bool Showable(string word) => Topical(word) && !_common.Value.Contains(word);

    // A word a slide may give to a month, a year or one night. The server's own filler stays in:
    // "minecraft" is nobody's word here, and still the word of the month of the new world.
    private bool Topical(string word) =>
        WrappedText.IsWord(word)
        && !WrappedText.IsStopWord(word)
        && !WrappedCorpus.IsLaughWord(word)
        && WrappedText.SwearRoot(word) is null
        && !WrappedText.IsSlur(word)
        && !WrappedText.IsSensitive([word])
        && !IsName(word);

    // "znać", "dostał", "dajcie", "chodzi": how people talk, not what about. The endings with a
    // Polish letter are told by the usual spelling, so "problem" and "golem" are no verbs. The
    // rest would take "finał", "kanał" and "świecie" with them, so there an ending counts only
    // when the server has used another form of the same verb too: "dostal" next to "dostac",
    // "robicie" next to "robi", "chodzi" next to "chodzic".
    private bool IsVerbForm(string folded, string spelling)
    {
        if (VerbEndings.Any(e => spelling.Length >= e.MinLength && spelling.EndsWith(e.Ending, StringComparison.Ordinal)))
            return true;

        // Nothing but a past tense ends like "widzieliście", whatever the verb does to its stem
        // ("wziąć" -> "wzięliście"). Nothing but a list: "na playliście" next to "playlista".
        var known = _data.Corpus.Words;
        foreach (var ending in PluralPastEndings)
        {
            if (folded.Length - ending.Length >= 2 && folded.EndsWith(ending, StringComparison.Ordinal))
                return ending != "liscie" || !known.ContainsKey(folded[..^4] + "sta");
        }

        foreach (var ending in PastEndings)
        {
            if (folded.Length - ending.Length < 3 || !folded.EndsWith(ending, StringComparison.Ordinal))
                continue;

            // "dostal" -> "dostac"; "widzial" -> "widziec", "chcial" -> "chciec".
            var stem = folded[..^ending.Length];
            var softened = stem.EndsWith("ia", StringComparison.Ordinal) ? stem[..^1] + "e" : null;
            if (known.ContainsKey(stem + "c") || (softened is not null && known.ContainsKey(softened + "c")))
                return true;

            // "zepsuł" next to "zepsuli" or "zepsuło", "widział" next to "widzieli". Only where
            // the usual spelling has the "ł": "serial" next to "seriali" is a noun.
            if (ending == "l" && spelling.EndsWith('ł')
                && (known.ContainsKey(stem + "li") || known.ContainsKey(stem + "lo") || (softened is not null && known.ContainsKey(softened + "li"))))
                return true;
        }

        if (folded.Length < 5)
            return false;

        // "słuchajcie": nothing but an imperative ends this way. "robicie" -> "robi": the plain "cie"
        // is also "świecie" and "zdjęcie", so it takes the verb it would come from.
        if (folded.EndsWith("jcie", StringComparison.Ordinal))
            return true;

        if (folded.Length >= 6 && folded.EndsWith("cie", StringComparison.Ordinal)
            && (known.ContainsKey(folded[..^3]) || WrappedText.IsStopWord(folded[..^3])))
            return true;

        // "jedziemy" -> "jedzie", "gramy" -> "gra", "grajmy" -> "graj". "filmy" and "problemy"
        // have no such word behind them, and "znajomy" does not end the way a verb does.
        if (folded.EndsWith("my", StringComparison.Ordinal) && folded[^3] is 'a' or 'e' or 'i' or 'y' or 'j' && known.ContainsKey(folded[..^2]))
            return true;

        // "zgadzam" -> "zgadza". The short ones never get here: "spam" next to "spać" stays.
        if (folded.EndsWith("am", StringComparison.Ordinal) && (known.ContainsKey(folded[..^1]) || known.ContainsKey(folded[..^1] + "c")))
            return true;

        // "robię" -> "robić", "myślę" -> "myśleć", "liczę" -> "liczyć", "widzę" -> "widzieć".
        // "ładowarkę" has no such verb.
        if (spelling.EndsWith('ę') && FirstPersonOf.Any(e => known.ContainsKey(folded[..^1] + e)))
            return true;

        // An infinitive typed without "ć": "robic" next to "robil".
        var last = folded[^1];
        if (last == 'c' && (known.ContainsKey(folded[..^1] + "l") || known.ContainsKey(folded[..^1] + "la") || known.ContainsKey(folded[..^1] + "lem")))
            return true;

        // "chodzi" -> "chodzic", "widzi" -> "widziec", "zalezy" -> "zalezec".
        return last is 'i' or 'y'
            && (known.ContainsKey(folded + "c") || known.ContainsKey(folded + "ec") || known.ContainsKey(folded[..^1] + "ec"));
    }

    // No year is "the year of ostatnio", and none is "the year of najlepszego": the wishes and
    // the superlatives ("najlepszy", "największa") come back every month.
    private static bool IsFiller(string folded) =>
        NotTopics.Contains(folded)
        || (folded.Length >= 8 && folded.StartsWith("naj", StringComparison.Ordinal) && folded.Contains("sz", StringComparison.Ordinal));

    // "kuby", "kubie", "wiktorowi": a name stem with an ending of a few letters.
    private bool IsName(string word) =>
        _nameStems.Value.Any(stem => word.StartsWith(stem, StringComparison.Ordinal) && word.Length - stem.Length <= (stem.Length <= 3 ? 2 : 3));

    private List<string> NameStems()
    {
        HashSet<string> stems = [];
        var names = _data.Users.Values
            .SelectMany(u => new[] { u.Username, u.GlobalName, u.Nickname })
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .SelectMany(n => WrappedText.Analyze(n!).Folded)
            .Concat(FirstNames);
        foreach (var name in names)
        {
            if (name.Length < 3 || !name.All(char.IsLetter))
                continue;

            // Polish cases change the last vowel ("kuba", "kuby", "kubie"), so the stem is the name without it.
            var stem = name.Length >= 4 && "aeiouy".Contains(name[^1], StringComparison.Ordinal) ? name[..^1] : name;
            stems.Add(stem);
        }

        return [.. stems];
    }

    private static Dictionary<string, WordUse> Uses(IReadOnlyList<WrappedMessage> messages, HashSet<string> words)
    {
        Dictionary<string, WordUse> uses = [];
        foreach (var message in messages)
        {
            if (!WrappedCorpus.Counts(message))
                continue;

            for (var i = 0; i < message.Text.Folded.Length; i++)
            {
                var word = message.Text.Folded[i];
                if (!words.Contains(word))
                    continue;

                if (!uses.TryGetValue(word, out var use))
                    uses[word] = use = new WordUse();
                use.Days.Add(message.Day);
                var raw = message.Text.Tokens[i];
                use.Spellings[raw] = use.Spellings.GetValueOrDefault(raw) + 1;
            }
        }

        return uses;
    }

    // The word the member starts messages with, when one word opens a visible share of them.
    private static (string? Word, double Share) Opener(List<WrappedMessage> text)
    {
        var eligible = text.Where(m => m.Text.Folded.Length >= 2 && m.Text.Folded[0].All(char.IsLetter)).ToList();
        if (eligible.Count < 30)
            return (null, 0);

        var top = eligible.GroupBy(m => m.Text.Folded[0])
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .First();
        // One message in twenty: nobody opens much more than that with the same word.
        var share = WrappedSlice.Share(top.Count(), eligible.Count);
        if (top.Count() < 8 || share < 0.05 || WrappedText.SwearRoot(top.Key) is not null || WrappedText.IsSlur(top.Key))
            return (null, 0);

        var spelling = top.GroupBy(m => m.Text.Tokens[0]).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
        return (spelling, share);
    }

    // The short message the member keeps sending word for word: a catchphrase.
    private (string? Text, int Count) Echo(List<WrappedMessage> text)
    {
        var top = text
            .Where(m => m.Text.Folded.Length <= 5
                && _slice.Quotable(m)
                && !m.Text.Folded.Any(WrappedText.IsSlur)
                && m.Text.Folded.Any(t => !WrappedCorpus.IsLaughWord(t))
                && (m.Text.Folded.Length >= 2 || !WrappedText.IsStopWord(m.Text.Folded[0])))
            .GroupBy(m => string.Join(' ', m.Text.Folded))
            .Where(g => g.Count() >= 3 && g.Key.Length >= 3)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Key.Length)
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .FirstOrDefault();
        if (top is null)
            return (null, 0);

        var spelling = top.GroupBy(m => string.Join(' ', m.Text.Tokens))
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .First().Key;
        return (spelling, top.Count());
    }

    // The message that sounds most like its author: the most of their own words per word.
    public WrappedQuoteDto? MostYou(ulong userId)
    {
        var corpus = _corpus.Value;
        if (!corpus.ByAuthor.TryGetValue(userId, out var own) || corpus.AuthorTotals[userId] < 200)
            return null;

        var ownTotal = corpus.AuthorTotals[userId];
        var otherTotal = corpus.Total - ownTotal;
        if (otherTotal < 500)
            return null;

        var prior = _data.Corpus;
        Dictionary<string, double> scores = [];
        foreach (var (word, count) in own)
        {
            if (!Showable(word))
                continue;

            var z = WrappedCorpus.LogOdds(count, ownTotal, corpus.Words[word] - count, otherTotal, prior.Words.GetValueOrDefault(word), prior.Total);
            if (z > 0)
                scores[word] = z;
        }

        WrappedMessage? best = null;
        double bestScore = 0;
        foreach (var message in _slice.Of(userId))
        {
            var text = message.Text;
            if (!WrappedCorpus.Counts(message) || text.Folded.Length is < 4 or > 25 || text.Plain.Length > 160
                || text.HasLink || text.HasMention || !_slice.Quotable(message) || text.Folded.Any(WrappedText.IsSlur))
                continue;

            double sum = 0;
            var strong = 0;
            foreach (var word in text.Folded.Distinct())
            {
                if (!scores.TryGetValue(word, out var z))
                    continue;

                sum += z;
                if (z >= Significant)
                    strong++;
            }

            // One word that is clearly theirs is enough; the rest of the message adds to the score.
            var score = sum / Math.Sqrt(text.Folded.Length);
            if (strong >= 1 && score > bestScore)
                (best, bestScore) = (message, score);
        }

        return best is null ? null : _slice.Quote(best);
    }

    // ---- Laughs ----

    public WrappedLaughDto? Laugh(ulong userId)
    {
        var tally = Laughs(_slice.Of(userId));
        if (tally.Messages < 8)
            return null;

        var factions = Ordered(tally.Factions);
        var longest = tally.Longest is { Text.Xd: { Length: >= 5 } } ? tally.Longest : null;
        return new WrappedLaughDto(
            factions[0].Label,
            tally.Messages,
            WrappedSlice.Share(tally.Messages, tally.Said),
            factions,
            longest is null ? null : Clip(longest.Text.Xd!, 48),
            longest is null ? null : WrappedSlice.LocalStamp(longest.CreatedAtUtc));
    }

    // The member's laugh faction and the share of messages with a laugh, for the awards.
    public (string? Faction, int Messages, double Rate) LaughProfile(ulong userId)
    {
        var tally = Laughs(_slice.Of(userId));
        return tally.Messages == 0
            ? (null, 0, 0)
            : (Ordered(tally.Factions)[0].Label, tally.Messages, WrappedSlice.Share(tally.Messages, tally.Said));
    }

    // The laugh factions of the server as a parliament: seats by D'Hondt, like the Sejm.
    public WrappedLaughParliamentDto? Parliament()
    {
        var tally = Laughs(_slice.Messages);
        if (tally.Messages < 50)
            return null;

        var seats = DHondt(tally.Factions, Seats);
        var factions = tally.Factions
            .Where(f => seats[f.Key] > 0)
            .OrderByDescending(f => seats[f.Key])
            .ThenByDescending(f => f.Value)
            .ThenBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => new WrappedLaughSeatsDto(f.Key, f.Value, seats[f.Key]))
            .ToList();

        var byYear = _data.Messages.GroupBy(m => m.Local.Year)
            .OrderBy(g => g.Key)
            .Select(g => (Year: g.Key, Tally: Laughs(g)))
            .Where(y => y.Tally.Messages >= 30)
            .Select(y => new WrappedLabelCountDto(Ordered(y.Tally.Factions)[0].Label, y.Year))
            .ToList();

        return new WrappedLaughParliamentDto(tally.Messages, factions, byYear);
    }

    private static LaughTally Laughs(IEnumerable<WrappedMessage> messages)
    {
        var tally = new LaughTally();
        foreach (var message in messages)
        {
            var text = message.Text;
            if (!Said(message) || (text.Plain.Length == 0 && text.Laugh == LaughFamily.None && text.CustomEmotes == 0))
                continue;

            tally.Said++;
            if (text.Laugh == LaughFamily.None)
                continue;

            tally.Messages++;
            if (text.Xd is { } xd)
            {
                Count(tally.Factions, XdFaction(xd));
                if (tally.Longest is null || xd.Length > tally.Longest.Text.Xd!.Length)
                    tally.Longest = message;
            }

            if (text.Laugh.HasFlag(LaughFamily.Haha)) Count(tally.Factions, "haha");
            if (text.Laugh.HasFlag(LaughFamily.Lol)) Count(tally.Factions, "lol");
            if (text.Laugh.HasFlag(LaughFamily.Beka)) Count(tally.Factions, "beka");
            if (text.Laugh.HasFlag(LaughFamily.Emoji)) Count(tally.Factions, "emoji");
            if (text.Laugh.HasFlag(LaughFamily.Emoticon)) Count(tally.Factions, "emoticon");
        }

        return tally;
    }

    // The casing is the faction: "xD", "XD", "xd" and the rare "Xd" are four different people.
    private static string XdFaction(string xd)
    {
        var upperX = char.IsUpper(xd[0]);
        var upperD = char.IsUpper(xd.First(c => c is 'd' or 'D'));
        return (upperX, upperD) switch
        {
            (false, true) => "xD",
            (true, true) => "XD",
            (false, false) => "xd",
            _ => "Xd",
        };
    }

    private static Dictionary<string, int> DHondt(Dictionary<string, int> votes, int seats)
    {
        var won = votes.Keys.ToDictionary(k => k, _ => 0);
        for (var seat = 0; seat < seats; seat++)
        {
            var winner = votes
                .OrderByDescending(v => v.Value / (double)(won[v.Key] + 1))
                .ThenBy(v => v.Key, StringComparer.Ordinal)
                .First().Key;
            won[winner]++;
        }

        return won;
    }

    // ---- Diacritics ----

    public WrappedDiacriticsDto? Diacritics(ulong userId)
    {
        var scope = _slice.Period.IsAllTime ? "all" : "year";
        var own = Ogonki(_slice.Of(userId));
        var server = _ogonki.Value;
        if (own.Proper + own.Bare < 20 && !_slice.Period.IsAllTime)
        {
            own = Ogonki(_data.AllOf(userId));
            server = Ogonki(_data.Messages);
            scope = "all";
        }

        if (own.Proper + own.Bare < 20)
            return null;

        var share = WrappedSlice.Share(own.Proper, own.Proper + own.Bare);
        var label = share switch
        {
            >= 0.9 => "guardian",
            >= 0.4 => "sometimes",
            >= 0.1 => "rarely",
            _ => "nokia",
        };

        // The pair that shows the habit best: the proper form of a careful writer, the bare one of a lazy one.
        var careful = share >= 0.4;
        var hero = own.Pairs
            .OrderByDescending(p => careful ? p.Value.Proper : p.Value.Bare)
            .ThenByDescending(p => p.Value.Proper + p.Value.Bare)
            .ThenBy(p => p.Key, StringComparer.Ordinal)
            .First();

        return new WrappedDiacriticsDto(
            scope, share, own.Proper, own.Bare, hero.Key, WrappedText.DiacriticPairs[hero.Key], hero.Value.Bare, hero.Value.Proper,
            label, WrappedSlice.Share(server.Proper, server.Proper + server.Bare));
    }

    // Share of the proper forms, or null when the member typed too few of the words that tell.
    public double? DiacriticShare(ulong userId)
    {
        var own = Ogonki(_slice.Of(userId));
        return own.Proper + own.Bare < 20 ? null : WrappedSlice.Share(own.Proper, own.Proper + own.Bare);
    }

    private static OgonkiTally Ogonki(IEnumerable<WrappedMessage> messages)
    {
        var tally = new OgonkiTally();
        HashSet<string> seen = [];
        foreach (var message in messages)
        {
            if (!WrappedCorpus.Counts(message))
                continue;

            seen.Clear();
            foreach (var token in message.Text.Tokens)
            {
                if (!seen.Add(token))
                    continue;

                if (WrappedText.DiacriticProper.TryGetValue(token, out var bare))
                {
                    tally.Proper++;
                    var pair = tally.Pairs.GetValueOrDefault(bare);
                    tally.Pairs[bare] = (pair.Proper + 1, pair.Bare);
                }
                else if (WrappedText.DiacriticPairs.ContainsKey(token))
                {
                    tally.Bare++;
                    var pair = tally.Pairs.GetValueOrDefault(token);
                    tally.Pairs[token] = (pair.Proper, pair.Bare + 1);
                }
            }
        }

        return tally;
    }

    // ---- Swears ----

    public WrappedSwearsDto? Swears(ulong userId)
    {
        if (!_swears.Value.TryGetValue(userId, out var own))
            return null;

        var clean = own.Total == 0 && own.TextMessages >= 200;
        if (own.Total < 5 && !clean)
            return null;

        var ranked = _swears.Value.Where(s => s.Value.TextMessages >= 30).ToDictionary(s => s.Key, s => s.Value.Per100);
        return new WrappedSwearsDto(
            own.Total,
            Math.Round(own.Per100, 1),
            own.Total == 0 ? 0 : _slice.Rank(ranked, userId),
            ranked.Count,
            [.. own.Roots.OrderByDescending(r => r.Value).ThenBy(r => r.Key, StringComparer.Ordinal).Select(r => new WrappedLabelCountDto(RootLabels[r.Key], r.Value))],
            own.Forms.Count,
            own.Forms.Count == 0 ? null : own.Forms.OrderByDescending(f => f.Value).ThenBy(f => f.Key, StringComparer.Ordinal).First().Key,
            own.CommaUses >= 8 ? WrappedSlice.Share(own.CommaMiddle, own.CommaUses) : null,
            clean);
    }

    // Messages with a swear, their rate per 100 and the text messages they are out of.
    public (int Messages, double Per100, int TextMessages) SwearProfile(ulong userId) =>
        _swears.Value.TryGetValue(userId, out var own) ? (own.Total, own.Per100, own.TextMessages) : (0, 0, 0);

    // Messages with a swear per 100 text messages, for members with enough text to rank.
    public IReadOnlyDictionary<ulong, double> SwearRates() =>
        _swears.Value.Where(s => s.Value.TextMessages >= 30).ToDictionary(s => s.Key, s => s.Value.Per100);

    private static Dictionary<ulong, SwearTally> Swears(IEnumerable<WrappedMessage> messages)
    {
        Dictionary<ulong, SwearTally> tallies = [];
        HashSet<string> roots = [];
        foreach (var message in messages)
        {
            if (!WrappedCorpus.Counts(message))
                continue;

            if (!tallies.TryGetValue(message.AuthorId, out var tally))
                tallies[message.AuthorId] = tally = new SwearTally();
            tally.TextMessages++;

            roots.Clear();
            var folded = message.Text.Folded;
            for (var i = 0; i < folded.Length; i++)
            {
                if (WrappedText.SwearRoot(folded[i]) is not { } root)
                    continue;

                roots.Add(root);
                var raw = message.Text.Tokens[i];
                tally.Forms[raw] = tally.Forms.GetValueOrDefault(raw) + 1;

                // "kurwa" in the middle of a sentence is punctuation, not a swear.
                if (folded[i] == "kurwa" && folded.Length >= 4)
                {
                    tally.CommaUses++;
                    if (i > 0 && i < folded.Length - 1)
                        tally.CommaMiddle++;
                }
            }

            if (roots.Count == 0)
                continue;

            tally.Total++;
            foreach (var root in roots)
                Count(tally.Roots, root);
        }

        return tallies;
    }

    // ---- Style ----

    public WrappedStyleDto? Style(ulong userId)
    {
        if (!_styles.Value.TryGetValue(userId, out var own) || own.Lengths.Count < 25)
            return null;

        var lengths = own.Lengths.Order().ToList();
        var median = lengths[lengths.Count / 2];
        var p90 = lengths[(int)(lengths.Count * 0.9)];
        var meanRun = own.Runs.Count == 0 ? 1 : own.Runs.Average();

        string archetype;
        if (p90 >= 280 || lengths.Count(l => l >= 500) >= 5) archetype = "essayist";
        else if (meanRun >= 2.2 && median <= 30) archetype = "machineGun";
        else if (median <= 12) archetype = "telegraphist";
        else if (meanRun <= 1.2 && median is >= 13 and <= 60) archetype = "sniper";
        else archetype = "narrator";

        var (trait, traitShare) = Trait(own);
        return new WrappedStyleDto(
            archetype,
            median,
            Math.Round(meanRun, 2),
            trait,
            traitShare,
            own.Longest?.Text.Plain.Length ?? 0,
            own.Longest is null ? null : WrappedSlice.LocalStamp(own.Longest.CreatedAtUtc),
            own.MonologueMessages >= 6 ? own.MonologueMessages : 0,
            own.MonologueMessages >= 6 ? WrappedSlice.LocalStamp(own.MonologueAtUtc) : null,
            own.StretchRun >= 5 ? Clip(own.StretchWord!, 40) : null,
            own.StretchRun >= 5 ? own.StretchRun : 0);
    }

    // The habit that sets the member apart from everybody else, tested as two proportions.
    private (string? Trait, double Share) Trait(StyleTally own)
    {
        var everyone = _styles.Value.Values;
        var total = everyone.Sum(s => s.Lengths.Count);
        double n1 = own.Lengths.Count, n2 = total - own.Lengths.Count;
        if (n2 < 100)
            return (null, 0);

        string? best = null;
        double bestZ = 2, bestShare = 0;
        for (var i = 0; i < TraitNames.Length; i++)
        {
            if (own.Traits[i] < 5)
                continue;

            var others = everyone.Sum(s => s.Traits[i]) - own.Traits[i];
            double p1 = own.Traits[i] / n1, p2 = others / n2, pooled = (own.Traits[i] + others) / (n1 + n2);
            var deviation = Math.Sqrt(pooled * (1 - pooled) * ((1 / n1) + (1 / n2)));
            if (deviation <= 0)
                continue;

            var z = (p1 - p2) / deviation;
            if (z > bestZ)
                (best, bestZ, bestShare) = (TraitNames[i], z, Math.Round(p1, 4));
        }

        return (best, bestShare);
    }

    // The longest run of messages in a row by one person, with nobody getting a word in.
    public WrappedPersonValueDto? Monologue()
    {
        var top = _styles.Value
            .Where(s => s.Value.MonologueMessages >= 6 && _data.IsPresentable(s.Key))
            .OrderByDescending(s => s.Value.MonologueMessages)
            .ThenBy(s => s.Value.MonologueAtUtc)
            .FirstOrDefault();
        return top.Value is null ? null : new WrappedPersonValueDto(_slice.Member(top.Key), top.Value.MonologueMessages);
    }

    // What the awards read: median length, mean run and messages in capitals.
    public (int MedianLength, double MeanRun, int TextMessages, int Caps, int Longest) StyleProfile(ulong userId)
    {
        if (!_styles.Value.TryGetValue(userId, out var own) || own.Lengths.Count == 0)
            return (0, 0, 0, 0, 0);

        var lengths = own.Lengths.Order().ToList();
        return (
            lengths[lengths.Count / 2],
            own.Runs.Count == 0 ? 1 : own.Runs.Average(),
            lengths.Count,
            own.Traits[2],
            own.Longest?.Text.Plain.Length ?? 0);
    }

    private Dictionary<ulong, StyleTally> Styles()
    {
        Dictionary<ulong, StyleTally> tallies = [];
        StyleTally Of(ulong userId)
        {
            if (!tallies.TryGetValue(userId, out var tally))
                tallies[userId] = tally = new StyleTally();
            return tally;
        }

        foreach (var channel in _slice.Chat.GroupBy(m => m.SourceChannelId))
        {
            ulong? author = null;
            var run = 0;
            DateTime runStart = default, last = default;
            void Flush()
            {
                if (author is not { } id || run == 0)
                    return;

                var tally = Of(id);
                tally.Runs.Add(run);
                if (run > tally.MonologueMessages)
                    (tally.MonologueMessages, tally.MonologueAtUtc) = (run, runStart);
            }

            foreach (var message in channel)
            {
                if (message.AuthorId == author && message.CreatedAtUtc - last <= RunBreak)
                {
                    run++;
                }
                else
                {
                    Flush();
                    (author, run, runStart) = (message.AuthorId, 1, message.CreatedAtUtc);
                }

                last = message.CreatedAtUtc;
            }

            Flush();
        }

        foreach (var message in _slice.Messages)
        {
            if (!IsText(message))
                continue;

            var tally = Of(message.AuthorId);
            var plain = message.Text.Plain;
            tally.Lengths.Add(plain.Length);
            if (tally.Longest is null || plain.Length > tally.Longest.Text.Plain.Length)
                tally.Longest = message;

            if (plain.EndsWith('.') && !plain.EndsWith("..", StringComparison.Ordinal)) tally.Traits[0]++;
            if (plain.Contains("...", StringComparison.Ordinal) || plain.Contains('…')) tally.Traits[1]++;

            var letters = plain.Count(char.IsLetter);
            if (letters >= 8 && plain.Count(char.IsUpper) >= 0.8 * letters) tally.Traits[2]++;

            var stretched = false;
            for (var i = 0; i < message.Text.Tokens.Length; i++)
            {
                if (WrappedCorpus.IsLaughWord(message.Text.Folded[i]))
                    continue;

                var longest = WrappedText.LongestRun(message.Text.Tokens[i]);
                stretched |= longest >= 3;
                if (longest > tally.StretchRun && _slice.Quotable(message))
                    (tally.StretchRun, tally.StretchWord) = (longest, message.Text.Tokens[i]);
            }

            if (stretched) tally.Traits[3]++;
            if (message.Text.Tokens.Length >= 6 && plain.IndexOfAny(['.', ',', '!', '?', ';', ':']) < 0) tally.Traits[4]++;
            if (plain.Contains('!')) tally.Traits[5]++;
        }

        return tallies;
    }

    // ---- The server's words ----

    public WrappedServerWordsDto? ServerWords()
    {
        var corpus = _corpus.Value;
        if (corpus.Total < 500)
            return null;

        var (word, messages, authors, runnersUp) = WordOfYear(corpus);
        var swears = _swears.Value.Values;
        var greetings = _slice.Messages
            .Where(m => WrappedCorpus.Counts(m) && Greetings.ContainsKey(m.Text.Folded[0]))
            .GroupBy(m => Greetings[m.Text.Folded[0]])
            .Where(g => g.Count() >= 5)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(5)
            .Select(g => new WrappedLabelCountDto(g.Key, g.Count()))
            .ToList();

        return new WrappedServerWordsDto(
            word,
            messages,
            authors,
            runnersUp,
            MonthWords(corpus),
            _slice.Messages.Sum(m => m.Text.Tokens.Length),
            Math.Round(100.0 * swears.Sum(s => s.Total) / Math.Max(1, swears.Sum(s => s.TextMessages)), 1),
            greetings);
    }

    // The word this year had more of than the other years, used by several people, not one, with
    // the two next in line.
    private (string? Word, int Messages, int Authors, List<string> RunnersUp) WordOfYear(WrappedCorpus corpus)
    {
        var all = _data.Corpus;
        var otherTotal = all.Total - corpus.Total;
        if (_slice.Period.IsAllTime || otherTotal < 500)
            return (null, 0, 0, []);

        // A year of a few thousand words cannot ask for ten messages.
        var minMessages = (int)Math.Clamp(corpus.Total / 1500, 6, 10);
        var ranked = corpus.Words
            .Where(w => w.Value >= minMessages && corpus.AuthorsOf[w.Key].Count >= 3 && Topical(w.Key) && !IsFiller(w.Key))
            .Where(w => corpus.AuthorsOf[w.Key].Max(a => corpus.ByAuthor[a][w.Key]) <= 0.5 * w.Value)
            .Select(w => (
                Word: w.Key,
                Messages: w.Value,
                Z: WrappedCorpus.LogOdds(w.Value, corpus.Total, all.Words[w.Key] - w.Value, otherTotal, all.Words[w.Key], all.Total)))
            .Where(w => w.Z >= Significant)
            .OrderByDescending(w => w.Z)
            .ThenBy(w => w.Word, StringComparer.Ordinal)
            .Take(30);

        (string? Word, int Messages, int Authors) best = (null, 0, 0);
        List<string> runnersUp = [];
        HashSet<string> stems = [];
        foreach (var candidate in ranked)
        {
            var spelling = Spelling(candidate.Word, _slice.Messages);
            if (IsVerbForm(candidate.Word, spelling) || !stems.Add(WrappedText.Stem(candidate.Word)))
                continue;

            if (best.Word is null)
                best = (spelling, candidate.Messages, corpus.AuthorsOf[candidate.Word].Count);
            else
                runnersUp.Add(spelling);

            if (runnersUp.Count == 2)
                break;
        }

        return (best.Word, best.Messages, best.Authors, runnersUp);
    }

    // One word per month: what that month had more of than the rest of the year.
    private List<string?> MonthWords(WrappedCorpus corpus)
    {
        var words = new string?[12];
        if (_slice.Period.IsAllTime)
            return [];

        List<(int Month, string Word, double Z)> candidates = [];
        foreach (var month in _slice.Messages.GroupBy(m => m.Local.Month))
        {
            var messages = month.ToList();
            if (messages.Count < 40)
                continue;

            var own = WrappedCorpus.Build(messages);
            var otherTotal = corpus.Total - own.Total;
            if (otherTotal < 300)
                continue;

            candidates.AddRange(own.Words
                .Where(w => w.Value >= 3 && own.AuthorsOf[w.Key].Count >= 2 && Topical(w.Key) && !IsFiller(w.Key))
                .Select(w => (
                    month.Key,
                    w.Key,
                    WrappedCorpus.LogOdds(w.Value, own.Total, corpus.Words[w.Key] - w.Value, otherTotal, corpus.Words[w.Key], corpus.Total)))
                .Where(c => c.Item3 >= Significant));
        }

        HashSet<string> taken = [];
        foreach (var (month, word, _) in candidates.OrderByDescending(c => c.Z).ThenBy(c => c.Word, StringComparer.Ordinal))
        {
            if (words[month - 1] is not null || taken.Contains(WrappedText.Stem(word)))
                continue;

            var spelling = Spelling(word, _slice.Messages.Where(m => m.Local.Month == month));
            if (IsVerbForm(word, spelling))
                continue;

            taken.Add(WrappedText.Stem(word));
            words[month - 1] = spelling;
        }

        return [.. words];
    }

    // The words a set of messages (one night, one session) had more of than the rest of the period.
    public IReadOnlyList<string> Distinctive(IReadOnlyList<WrappedMessage> messages, int take)
    {
        var corpus = _corpus.Value;
        var own = WrappedCorpus.Build(messages);
        var otherTotal = corpus.Total - own.Total;
        if (own.Total < 50 || otherTotal < 300)
            return [];

        // "godziny" and "godzinę" are one word of the night, not two.
        HashSet<string> stems = [];
        return [.. own.Words
            .Where(w => w.Value >= 3 && own.AuthorsOf[w.Key].Count >= 2 && corpus.Words.ContainsKey(w.Key) && Topical(w.Key))
            .Select(w => (
                Word: w.Key,
                Z: WrappedCorpus.LogOdds(w.Value, own.Total, corpus.Words[w.Key] - w.Value, otherTotal, corpus.Words[w.Key], corpus.Total)))
            .Where(w => w.Z >= Significant)
            .OrderByDescending(w => w.Z)
            .ThenBy(w => w.Word, StringComparer.Ordinal)
            .Select(w => (w.Word, Spelling: Spelling(w.Word, messages)))
            .Where(w => !IsVerbForm(w.Word, w.Spelling) && stems.Add(WrappedText.Stem(w.Word)))
            .Take(take)
            .Select(w => w.Spelling)];
    }

    // The way people most often type a folded word.
    private static string Spelling(string folded, IEnumerable<WrappedMessage> messages)
    {
        Dictionary<string, int> spellings = [];
        foreach (var message in messages)
        {
            if (!WrappedCorpus.Counts(message))
                continue;

            for (var i = 0; i < message.Text.Folded.Length; i++)
            {
                if (message.Text.Folded[i] == folded)
                    Count(spellings, message.Text.Tokens[i]);
            }
        }

        return spellings.Count == 0
            ? folded
            : spellings.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key;
    }

    private static List<WrappedLabelCountDto> Ordered(Dictionary<string, int> counts) =>
        [.. counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.Ordinal).Select(c => new WrappedLabelCountDto(c.Key, c.Value))];

    private static void Count(Dictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;

    private static string Clip(string text, int length) => text.Length <= length ? text : text[..length] + "…";

    private sealed class WordUse
    {
        public HashSet<DateOnly> Days { get; } = [];
        public Dictionary<string, int> Spellings { get; } = [];

        public string Display => Spellings.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key;
    }

    private sealed class LaughTally
    {
        public Dictionary<string, int> Factions { get; } = [];
        public int Messages { get; set; }
        public int Said { get; set; }
        public WrappedMessage? Longest { get; set; }
    }

    private sealed class OgonkiTally
    {
        public int Proper { get; set; }
        public int Bare { get; set; }
        public Dictionary<string, (int Proper, int Bare)> Pairs { get; } = [];
    }

    private sealed class SwearTally
    {
        public int TextMessages { get; set; }
        public int Total { get; set; }
        public Dictionary<string, int> Roots { get; } = [];
        public Dictionary<string, int> Forms { get; } = [];
        public int CommaUses { get; set; }
        public int CommaMiddle { get; set; }

        public double Per100 => TextMessages == 0 ? 0 : 100.0 * Total / TextMessages;
    }

    private sealed class StyleTally
    {
        public List<int> Lengths { get; } = [];
        public List<int> Runs { get; } = [];
        public int[] Traits { get; } = new int[TraitNames.Length];
        public WrappedMessage? Longest { get; set; }
        public int MonologueMessages { get; set; }
        public DateTime MonologueAtUtc { get; set; }
        public int StretchRun { get; set; }
        public string? StretchWord { get; set; }
    }
}
