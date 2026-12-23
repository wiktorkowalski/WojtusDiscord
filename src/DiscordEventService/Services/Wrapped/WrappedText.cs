using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscordEventService.Services.Wrapped;

[Flags]
internal enum LaughFamily
{
    None = 0,
    Xd = 1,
    Haha = 2,
    Lol = 4,
    Beka = 8,
    Emoji = 16,
    Emoticon = 32,
}

// What the text slides need from one message, computed once at load.
// Tokens: lowercase words as typed. Folded: the same words without diacritics and with
// stretched letters collapsed ("nieeee" = "nie"), the form everything is counted by.
internal sealed class MessageText
{
    public static readonly MessageText Empty = new()
    {
        Plain = string.Empty,
        Tokens = [],
        Folded = [],
        Domains = [],
    };

    // The content without code, spoilers, quoted lines, links, mentions and custom emotes.
    public required string Plain { get; init; }
    public required string[] Tokens { get; init; }
    public required string[] Folded { get; init; }
    public required string[] Domains { get; init; }
    public int CustomEmotes { get; init; }
    public LaughFamily Laugh { get; init; }

    // The xD of the message as typed, when there is one: its casing is the faction.
    public string? Xd { get; init; }
    public bool HasMention { get; init; }
    public bool HasLink => Domains.Length > 0;
}

// Tokenizer and word lists for the text slides. Postgres has no Polish text search config
// here, so the text work is done in memory (32k messages take a few dozen milliseconds).
// Counting rules live with the calculators; this file only says what a word is.
internal static partial class WrappedText
{
    // The laugh emoji a message or a reaction can carry.
    public static readonly HashSet<string> LaughEmoji = ["😂", "🤣", "💀", "😆", "😹", "☠️"];

    // The same emoji by the names Discord gives them between colons.
    private static readonly HashSet<string> LaughShortcodes =
        new(["joy", "rofl", "skull", "laughing", "satisfied", "joy_cat", "skull_crossbones"], StringComparer.OrdinalIgnoreCase);

    public static bool IsLaughEmoteName(string name) => LaughEmoteName().IsMatch(name);

    // A command to some bot ("!play", "-skip", "m!rank", a bare "skip"): typed at a machine, not
    // said to people.
    public static bool IsCommand(string content) => Command().IsMatch(content) || BareCommand().IsMatch(content);

    public static MessageText Analyze(string content)
    {
        if (string.IsNullOrWhiteSpace(content) || IsCommand(content))
            return MessageText.Empty;

        var text = CodeBlock().Replace(content, " ");
        text = InlineCode().Replace(text, " ");
        text = Spoiler().Replace(text, " ");
        text = QuoteLine().Replace(text, " ");

        List<string> domains = [];
        text = Url().Replace(text, match =>
        {
            if (Uri.TryCreate(match.Value, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
                domains.Add(uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host);
            return " ";
        });

        var laugh = LaughFamily.None;
        var customEmotes = 0;
        text = CustomEmote().Replace(text, match =>
        {
            customEmotes++;
            if (IsLaughEmoteName(match.Groups[1].Value))
                laugh |= LaughFamily.Emoji;
            return " ";
        });

        // ":joy:" typed out (Discord left it as text, or the emote was not this server's): an
        // emote all the same, and its name is nobody's word.
        text = Shortcode().Replace(text, match =>
        {
            foreach (Capture name in match.Groups[1].Captures)
            {
                if (LaughShortcodes.Contains(name.Value) || IsLaughEmoteName(name.Value))
                    laugh |= LaughFamily.Emoji;
            }

            return " ";
        });

        var hasMention = Mention().IsMatch(text);
        text = Mention().Replace(text, " ");
        text = text.Trim();
        if (text.Length == 0)
        {
            return new MessageText
            {
                Plain = string.Empty,
                Tokens = [],
                Folded = [],
                Domains = [.. domains],
                CustomEmotes = customEmotes,
                Laugh = laugh,
                HasMention = hasMention,
            };
        }

        string? xd = null;
        if (XdLaugh().Match(text) is { Success: true } xdMatch)
        {
            laugh |= LaughFamily.Xd;
            xd = xdMatch.Value;
        }

        if (HahaLaugh().IsMatch(text)) laugh |= LaughFamily.Haha;
        if (LolLaugh().IsMatch(text)) laugh |= LaughFamily.Lol;
        if (BekaLaugh().IsMatch(text)) laugh |= LaughFamily.Beka;
        if (EmoticonLaugh().IsMatch(text)) laugh |= LaughFamily.Emoticon;
        if (LaughEmoji.Any(e => text.Contains(e, StringComparison.Ordinal))) laugh |= LaughFamily.Emoji;

        var tokens = Word().Matches(text.ToLowerInvariant()).Select(m => m.Value).ToArray();
        return new MessageText
        {
            Plain = text,
            Tokens = tokens,
            Folded = [.. tokens.Select(Fold)],
            Domains = [.. domains],
            CustomEmotes = customEmotes,
            Laugh = laugh,
            Xd = xd,
            HasMention = hasMention,
        };
    }

    // Lowercase input. Diacritics off (NFKD, "ł" by hand: it has no decomposition), and a letter
    // typed three or more times in a row becomes one ("nieeee" = "nie"; "zoo" stays).
    public static string Fold(string token)
    {
        string decomposed;
        try
        {
            decomposed = token.Normalize(NormalizationForm.FormKD);
        }
        catch (ArgumentException)
        {
            decomposed = token;
        }

        var folded = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                folded.Append(c == 'ł' ? 'l' : c);
        }

        return Stretch().Replace(folded.ToString(), "$1");
    }

    // The longest run of one letter in a word as typed ("nieeeee" = 5), for the stretch record.
    public static int LongestRun(string token)
    {
        int best = 0, run = 0;
        var previous = '\0';
        foreach (var c in token)
        {
            run = c == previous ? run + 1 : 1;
            previous = c;
            if (run > best && char.IsLetter(c))
                best = run;
        }

        return best;
    }

    // A crude Polish stem: only to keep "gra" and "gry" from taking two places on one list.
    public static string Stem(string folded)
    {
        foreach (var suffix in StemSuffixes)
        {
            if (folded.Length - suffix.Length >= 4 && folded.EndsWith(suffix, StringComparison.Ordinal))
                return folded[..^suffix.Length];
        }

        return folded;
    }

    public static bool IsStopWord(string folded) => StopWords.Contains(folded);

    // A word a slide may show as "your word": letters only, three or more of them.
    public static bool IsWord(string folded) => folded.Length >= 3 && folded.All(char.IsLetter);

    // The swear root of a folded token: "kurw", "jeb", "pierd", "chuj", "pizd", "gown", "dup",
    // "fuck"; null for an innocent word. Slurs are not in the lexicon on purpose: they are
    // neither counted nor shown.
    public static string? SwearRoot(string folded)
    {
        if (folded.Contains("kurw", StringComparison.Ordinal)) return "kurw";
        if (folded.Contains("chuj", StringComparison.Ordinal) || folded.StartsWith("huj", StringComparison.Ordinal)) return "chuj";
        // "jprdl": the same sentence without its vowels.
        if (folded.Contains("pierd", StringComparison.Ordinal) || folded is "jprdl" or "jpdl" or "jprd") return "pierd";
        if (folded.Contains("jeb", StringComparison.Ordinal)) return "jeb";
        if (folded.Contains("pizd", StringComparison.Ordinal)) return "pizd";
        if (folded.StartsWith("gown", StringComparison.Ordinal)) return "gown";
        if (DupaWord().IsMatch(folded)) return "dup";
        if (EnglishSwear().IsMatch(folded)) return "fuck";
        return null;
    }

    public static bool IsSensitive(IEnumerable<string> folded) => folded.Any(t => Sensitive().IsMatch(t));

    public static bool IsSensitive(string content) =>
        IsSensitive(Word().Matches(content.ToLowerInvariant()).Select(m => Fold(m.Value)));

    public static string MaskSpoilers(string content) => Spoiler().Replace(content, "▇▇▇");

    // Words no slide ever shows as somebody's word, however often they were typed.
    public static bool IsSlur(string folded) => Slur().IsMatch(folded);

    // Word pairs where the form without the diacritic is not a Polish word of its own, so
    // "sie" can only be a "się" typed without one. Key: the bare form, value: the proper one.
    public static readonly IReadOnlyDictionary<string, string> DiacriticPairs =
        ("sie:się juz:już tez:też cos:coś ktos:ktoś bede:będę bedzie:będzie moze:może mozna:można zeby:żeby "
        + "wiec:więc dzieki:dzięki prosze:proszę jesli:jeśli wlasnie:właśnie zle:źle cie:cię bylo:było byl:był mial:miał "
        + "chcial:chciał wiecej:więcej troche:trochę gdzies:gdzieś kiedys:kiedyś jakis:jakiś zaden:żaden kazdy:każdy "
        + "ktory:który pozniej:później duzo:dużo moge:mogę musze:muszę ide:idę robie:robię mowie:mówię bylem:byłem "
        + "rowniez:również ktora:która ktore:które czesc:cześć dziekuje:dziękuję pieniadze:pieniądze mysle:myślę "
        + "widze:widzę wezme:wezmę zrobie:zrobię duzy:duży zadnego:żadnego dopoki:dopóki")
        .Split(' ')
        .Select(pair => pair.Split(':'))
        .ToDictionary(pair => pair[0], pair => pair[1]);

    // The same pairs by their proper form.
    public static readonly IReadOnlyDictionary<string, string> DiacriticProper =
        DiacriticPairs.ToDictionary(p => p.Value, p => p.Key);

    private static readonly string[] StemSuffixes =
    [
        "ami", "ach", "owi", "ego", "emu", "ymi", "imi", "iem", "om", "em", "ow", "ie", "ej", "ym", "im",
        "a", "e", "y", "i", "u", "o",
    ];

    // Function words, Polish and English, folded. A word here is never anybody's "word of the year".
    private static readonly HashSet<string> StopWords =
    [
        .. ("a aby ach acz aczkolwiek aj albo ale alez ani az bardziej bardzo bez bo bowiem by byc byl byla byli bylo "
            + "byly bym bys bede bedzie beda cala cali caly ci cie ciebie co cokolwiek cos czasami czasem czemu czy czyli "
            + "daleko dla dlaczego dlatego do dobra dobrze dokad dosc duzo dwa dwaj dwie dwoje dzis dzisiaj gdy gdyby gdyz "
            + "gdzie gdziekolwiek gdzies go i ich ile im inna inne inny innych iz ja jak jakas jakby jaki jakichs jakie "
            + "jakis jakiz jakkolwiek jako jakos je jeden jedna jednak jednakze jedno jego jej jemu jest jestem jeszcze "
            + "jesli jezeli juz kazdy kiedy kilka kims kto ktokolwiek ktos ktora ktore ktorego ktorej ktory ktorych ktorym "
            + "ktorzy ku lat lecz lub ma maja mam mamy mi miedzy mimo mna mnie moga moi moim moj moja moje moze mozliwe "
            + "mozna mu musi my na nad nam nami nas nasi nasz nasza nasze naszego naszych natomiast natychmiast nawet nia "
            + "nic nich nie niech niego niej niemu nigdy nim nimi niz no o obok od okolo on ona one oni ono oraz oto owszem "
            + "pan pana pani po pod podczas pomimo ponad poniewaz powinien powinna powinni powinno poza prawie przeciez "
            + "przed przede przedtem przez przy raz razie roku rowniez sam sama sa sie skad sobie soba sposob swoje ta tak "
            + "taka taki takie takze tam te tego tej tem ten teraz tez to toba tobie totez trzeba tu tutaj twoi twoim twoj "
            + "twoja twoje twym ty tych tylko tym u w wam wami was wasz wasza wasze we wedlug wiele wielu wiec wszyscy "
            + "wszystkich wszystkie wszystkim wszystko wtedy wy z za zaden zadna zadne zadnych zapewne zawsze ze zeby "
            + "znow znowu zostal jakies tyle tego czego kogo komu kim czym tych temu ktoras jestes jestesmy sa bylem bylam "
            + "byles bylas mial miala mieli mialem mialam masz macie mam mamy maja wiem wiesz wie wiemy wiecie chce chcesz "
            + "chcemy bedziesz bedziemy bedziecie moge mozesz mozemy moga musze musisz musimy trzeba chyba moze raczej "
            + "wlasnie dopiero potem pozniej wczesniej nadal dalej znaczy wgl ogole ogolnie generalnie typu tylko jeszcze "
            + "bardzo troche duzo malo wiecej mniej lepiej gorzej dobrze zle tutaj tam gdzie kiedy jak co kto czy bo ale "
            + "albo wiec zeby jakby niby ponoc podobno sumie prostu naprawde serio spoko dobra okej oki ok no nom noo nie "
            + "tak ta ten to ze na po do od za przy przez dla bez pod nad miedzy mnie mi ja ty on ona my wy oni one sie "
            + "se sb cb mn tb nw wiadomo dzieki dziekuje prosze czesc siema elo hej witam nara pa dobranoc dzien dobry "
            + "jest sa bylo beda ma maja byl robi robie robisz zrobic zrobie mowi mowie mowisz powiedziec dac daj dal "
            + "miec isc ide idziesz idzie idziemy chodz wez widze widzisz zobacz zobaczymy patrz slucham sluchaj mysle "
            + "myslisz kurde jakis jakas jakies cos ktos gdzies kiedys czemu dlaczego poniewaz chociaz choc nawet wlasnie "
            + "the a an and or but if then else for of on in at to from by with about as is are was were be been being "
            + "have has had do does did not no yes it its this that these those there here i you he she we they me my "
            + "your his her our their them us what which who whom when where why how all any both each few more most "
            + "other some such only own same so than too very can will just don should now im ive dont doesnt didnt "
            + "isnt arent wasnt cant wont youre thats theres lets gonna wanna gotta yeah yep nope okay like get got "
            + "one two also even still much many really well back out up down over under again into after before "
            + "amp nbsp http https www com pl gif png jpg "
            // Function words the first list missed, and the usual ways of gluing or misspelling them.
            + "zamiast oprocz procz wsrod wobec poprzez wzgledem odnosnie oba obie obaj oboje obu obydwa obydwie "
            + "takiego takiej takim takich takimi takiemu tamten tamta tamto tamtego tamtej tamtych tamtym kogos komus "
            + "czegos czemus czyms jakiegos jakiejs jakims kazdego kazdej kazdym kazdemu swoj swoja swojego swojej swoim "
            + "swoich swoimi moich moimi mojego mojej twojego twojej siebie coz otoz zreszta jusz wogole napewno narazie "
            + "poprostu wkoncu wsumie odrazu przynajmniej conajmniej bynajmniej niezbyt zbyt nieco wrecz niemal ledwo "
            + "ledwie wlasciwie okay okey okej oke oki oks osz pare paru min godz sek tys yup yep nah "
            // An emote called by its name, without the colons.
            + "joy sob rofl").Split(' ', StringSplitOptions.RemoveEmptyEntries),
    ];

    [GeneratedRegex(@"```[\s\S]*?```")]
    private static partial Regex CodeBlock();

    [GeneratedRegex(@"`[^`\n]+`")]
    private static partial Regex InlineCode();

    [GeneratedRegex(@"\|\|[\s\S]*?\|\|")]
    private static partial Regex Spoiler();

    [GeneratedRegex(@"^>.*$", RegexOptions.Multiline)]
    private static partial Regex QuoteLine();

    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    [GeneratedRegex(@"<a?:(\w+):\d+>")]
    private static partial Regex CustomEmote();

    [GeneratedRegex(@"<(?:@[!&]?|#)\d+>|<t:\d+(?::\w)?>|@everyone|@here")]
    private static partial Regex Mention();

    // One name between colons or several in a row (":joy::joy:"), glued to a word or not. A name
    // has a letter in it, so the middle of "10:30:45" is not one.
    [GeneratedRegex(@"(?<!:)(?::(?=[0-9_+\-]*[A-Za-z])([A-Za-z0-9_+\-]{2,32}):)+(?!:)")]
    private static partial Regex Shortcode();

    // The prefixes bots listen to, right before a letter: "!play", "!!!skip" (Rythm on this
    // server), ".help", "-skip", ";;queue", "m!rank". Not "*" (it starts a correction of a typo),
    // and not ";" or "=" alone (";D", "=P"). And a short name with a colon glued to the command,
    // "gd:stats": lowercase on both sides, so "ok:D" and "PS: jutro" stay what they are, and no
    // second colon behind it, so "xd:joy:" stays a laugh with an emote.
    [GeneratedRegex(@"^\s*(?:(?:!{1,3}|[.$\-/?+]|;;|[a-z]{1,2}!)\p{L}|[a-z]{1,3}:(?![\w+\-]*:)[a-z]{2})")]
    private static partial Regex Command();

    // What music bots take without a prefix: "play <something>", or one of their words alone.
    [GeneratedRegex(@"^\s*(?:play(?:top|skip|next)?\s+\S.*|play|skip|queue|pause|resume|shuffle)\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex BareCommand();

    [GeneratedRegex(@"[\p{L}\p{Nd}]+(?:['’-][\p{L}]+)*")]
    private static partial Regex Word();

    [GeneratedRegex(@"(\p{L})\1{2,}")]
    private static partial Regex Stretch();

    [GeneratedRegex(@"(?<![\p{L}\p{Nd}])[xX]+[dD]+(?![\p{L}\p{Nd}])")]
    private static partial Regex XdLaugh();

    [GeneratedRegex(@"\b(?:a?(?:ha){2,}h?|(?:he){2,}h?|(?:hi){2,}|hue(?:hue)+|buahaha\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HahaLaugh();

    [GeneratedRegex(@"\b(?:lo+l|lmf?ao+|rotfl|kekw?|lul)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LolLaugh();

    [GeneratedRegex(@"\b(?:beka+|padlem|padłem|umarlem|umarłem|kwicze|kwiczę)\b", RegexOptions.IgnoreCase)]
    private static partial Regex BekaLaugh();

    [GeneratedRegex(@"(?<![\w:;])[:;]-?(?:D+|\){2,})(?!\w)")]
    private static partial Regex EmoticonLaugh();

    [GeneratedRegex("kek|lul|lol|xd|haha|smiech|beka|laugh|lmao|rofl", RegexOptions.IgnoreCase)]
    private static partial Regex LaughEmoteName();

    [GeneratedRegex(@"^(?:w|za|do|na)?dup(?:a|y|e|ie|o|a|ami|ach|sko|ska|sku|cia|ka|ki|ke|ek|ny|na|ne)$")]
    private static partial Regex DupaWord();

    [GeneratedRegex(@"^(?:fuck\w*|shit\w*|wtf|motherfuck\w*)$")]
    private static partial Regex EnglishSwear();

    [GeneratedRegex(@"^(?:peda[lł]|pedzi|ciot|czarnuch|nigg|niga|nigers|murzyn|zyd|cygan|kalek|downa?$|downie$|szmat|dziwk)")]
    private static partial Regex Slur();

    [GeneratedRegex(@"^(?:umar|umier|umrz|umre$|zmarl|pogrzeb|szpital|chorob|zachorow|rak(?:a|u|iem)?$|nowotw|depresj|depresyj|samoboj|zwolni|rozsta|rozwod|rozwied|rozwiod|dlug(?:i|u|ow|om|iem|ach|ami)?$|kredyt|(?:psycho|chemio)?terap|psychiat|smierc)")]
    private static partial Regex Sensitive();
}
