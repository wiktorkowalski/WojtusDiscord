using DiscordEventService.Services.Wrapped;
using Xunit;

namespace DiscordEventService.Tests;

// What a word is (WrappedText), how words are counted (WrappedCorpus) and how the Polish of the
// award texts is written (WrappedPolish). No database, no dataset.
public sealed class WrappedTextTests
{
    private const string Nbsp = " ";

    [Theory]
    [InlineData("")]
    [InlineData("   \n ")]
    [InlineData("!play despacito")]
    [InlineData("skip")]
    public void Analyze_BlankOrCommand_IsTheEmptyText(string content)
    {
        Assert.Same(MessageText.Empty, WrappedText.Analyze(content));
    }

    [Theory]
    [InlineData("!play despacito")]
    [InlineData(".help")]
    [InlineData("$balance")]
    [InlineData("-skip")]
    [InlineData("/roll 2d6")]
    [InlineData("?rank")]
    [InlineData("+rep ala")]
    [InlineData(";;queue")]
    [InlineData("m!rank")]
    [InlineData("  !np")]
    [InlineData("!!!play despacito")]
    [InlineData("!!!skip")]
    [InlineData("play despacito")]
    [InlineData("Play Despacito 2")]
    [InlineData("playtop cos fajnego")]
    [InlineData("play")]
    [InlineData("skip")]
    [InlineData("queue")]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("shuffle ")]
    [InlineData("gd:stats")]
    [InlineData("gd:editwebhook cos tam")]
    [InlineData("b:help")]
    public void IsCommand_PrefixBeforeALetterOrAMusicBotWord_IsACommand(string content)
    {
        Assert.True(WrappedText.IsCommand(content));
    }

    [Theory]
    [InlineData("*poprawka")]
    [InlineData(";D")]
    [InlineData("=P")]
    [InlineData("- lista zakupów")]
    [InlineData("-1")]
    [InlineData("!!!")]
    [InlineData("...no nie wiem")]
    [InlineData("playing games all day")]
    [InlineData("skip to my lou")]
    [InlineData("zwykłe zdanie")]
    [InlineData("ok:D")]
    [InlineData("PS: jutro")]
    [InlineData("a: tak")]
    [InlineData("10:30 będę")]
    [InlineData("xd:joy:")]
    public void IsCommand_OrdinaryText_IsNotACommand(string content)
    {
        Assert.False(WrappedText.IsCommand(content));
    }

    [Fact]
    public void Analyze_CodeSpoilersAndQuotedLines_AreNotTheAuthorsWords()
    {
        var text = WrappedText.Analyze(
            "> cytat kogoś innego\npatrz ```var sekret = 1;``` użyj `git push` zabił ||lokaj|| Żółw");

        Assert.Equal(["patrz", "użyj", "zabił", "żółw"], text.Tokens);
        Assert.Equal(["patrz", "uzyj", "zabil", "zolw"], text.Folded);
        Assert.DoesNotContain("sekret", text.Plain);
        Assert.DoesNotContain("lokaj", text.Plain);
        Assert.DoesNotContain("cytat", text.Plain);
        Assert.Equal(LaughFamily.None, text.Laugh);
        Assert.False(text.HasLink);
        Assert.False(text.HasMention);
    }

    [Fact]
    public void Analyze_Links_BecomeDomainsWithoutWww_AndLeaveNoWords()
    {
        var text = WrappedText.Analyze("zobacz https://www.youtube.com/watch?v=abc i http://Example.org/x oraz https://youtube.com/kot");

        Assert.Equal(["youtube.com", "example.org", "youtube.com"], text.Domains);
        Assert.Equal(["zobacz", "i", "oraz"], text.Tokens);
        Assert.True(text.HasLink);
    }

    [Fact]
    public void Analyze_CustomEmotesAndMentions_AreCountedAndTakenOutOfTheText()
    {
        var text = WrappedText.Analyze("<:pepe:123> <a:kekw:456> siema <@42> i <@!43> w <#77>");

        Assert.Equal(2, text.CustomEmotes);
        Assert.True(text.HasMention);
        Assert.Equal(["siema", "i", "w"], text.Tokens);

        // A custom emote with a laugh in its name is a laugh by emoji.
        Assert.Equal(LaughFamily.Emoji, text.Laugh);
        Assert.Null(text.Xd);
    }

    // ":joy:" left as text (an emote of another server, a client that did not turn it into the
    // emoji): its name is nobody's word. Families as in the laugh theory below: 1 xD, 16 emoji.
    [Theory]
    [InlineData(":joy: no nie", "no nie", 16)]
    [InlineData("no nie :joy::joy:", "no nie", 16)]
    [InlineData("dobre :kekw:", "dobre", 16)]
    [InlineData("xd:joy:", "xd", 1 | 16)]
    [InlineData(":thinking: hmm", "hmm", 0)]
    [InlineData("i co :1st_place_medal:", "i co", 0)]
    [InlineData("start 10:30:45", "start 10 30 45", 0)]
    [InlineData("wynik 3:2 potem 4:2", "wynik 3 2 potem 4 2", 0)]
    [InlineData("uwaga: to nie: emotka", "uwaga to nie emotka", 0)]
    public void Analyze_AnEmoteTypedOutByName_IsNoWord_AndALaughWhenItsNameIsOne(string content, string words, int families)
    {
        var text = WrappedText.Analyze(content);

        Assert.Equal(words.Split(' '), text.Tokens);
        Assert.Equal((LaughFamily)families, text.Laugh);
        Assert.Equal(0, text.CustomEmotes);
    }

    [Fact]
    public void Analyze_NothingButAnEmoteOrALink_HasNoWordsButKeepsWhatItSaw()
    {
        var emote = WrappedText.Analyze("<:pepe:123>");
        Assert.Empty(emote.Tokens);
        Assert.Equal(string.Empty, emote.Plain);
        Assert.Equal(1, emote.CustomEmotes);

        var link = WrappedText.Analyze("https://tenor.com/view/kot-123");
        Assert.Empty(link.Tokens);
        Assert.Equal(["tenor.com"], link.Domains);

        var ping = WrappedText.Analyze("@everyone");
        Assert.True(ping.HasMention);
        Assert.Empty(ping.Tokens);
    }

    // Families as their flag values: 1 xD, 2 haha, 4 lol, 8 beka, 16 emoji, 32 emoticon.
    [Theory]
    [InlineData("ale beka xDDD", 1 | 8, "xDDD")]
    [InlineData("XD", 1, "XD")]
    [InlineData("no i xd", 1, "xd")]
    [InlineData("Xd", 1, "Xd")]
    [InlineData("hahaha dobre", 2, null)]
    [InlineData("Hehe", 2, null)]
    [InlineData("ahahah", 2, null)]
    [InlineData("lol", 4, null)]
    [InlineData("LMAO", 4, null)]
    [InlineData("kekw", 4, null)]
    [InlineData("padłem", 8, null)]
    [InlineData("tak :D", 32, null)]
    [InlineData("no :))", 32, null)]
    [InlineData("😂", 16, null)]
    [InlineData("nie żyję 💀", 16, null)]
    [InlineData("haha xD lol", 1 | 2 | 4, "xD")]
    public void Analyze_Laughs_AreSortedIntoFamilies_AndTheXdKeepsItsCasing(string content, int families, string? xd)
    {
        var text = WrappedText.Analyze(content);

        Assert.Equal((LaughFamily)families, text.Laugh);
        Assert.Equal(xd, text.Xd);
    }

    [Theory]
    [InlineData("Lolek i Bolek")]
    [InlineData("xdrive i taxd")]
    [InlineData("bekać nie wolno")]
    [InlineData("aha ok")]
    [InlineData("chichot")]
    [InlineData("to :) jest ok")]
    [InlineData("godzina 12:00")]
    public void Analyze_OrdinaryWords_AreNotALaugh(string content)
    {
        var text = WrappedText.Analyze(content);

        Assert.Equal(LaughFamily.None, text.Laugh);
        Assert.Null(text.Xd);
    }

    [Theory]
    [InlineData("żółć", "zolc")]
    [InlineData("łódź", "lodz")]
    [InlineData("nieeee", "nie")]
    [InlineData("taaak", "tak")]
    [InlineData("xddd", "xd")]
    [InlineData("zoo", "zoo")]
    [InlineData("kot", "kot")]
    public void Fold_DropsDiacriticsAndStretchedLetters(string token, string folded)
    {
        Assert.Equal(folded, WrappedText.Fold(token));
    }

    [Theory]
    [InlineData("nieeeee", 5)]
    [InlineData("zoo", 2)]
    [InlineData("abc", 1)]
    [InlineData("", 0)]
    [InlineData("1111", 0)]
    public void LongestRun_IsTheLongestRepeatOfOneLetter(string token, int run)
    {
        Assert.Equal(run, WrappedText.LongestRun(token));
    }

    [Theory]
    [InlineData("serwerami", "serwer")]
    [InlineData("serwerach", "serwer")]
    [InlineData("serwerowi", "serwer")]
    [InlineData("serwer", "serwer")]
    [InlineData("fabryka", "fabryk")]
    [InlineData("fabryki", "fabryk")]
    [InlineData("gra", "gra")]
    [InlineData("gry", "gry")]
    [InlineData("domem", "domem")]
    public void Stem_CutsACaseEnding_ButNeverBelowFourLetters(string folded, string stem)
    {
        Assert.Equal(stem, WrappedText.Stem(folded));
    }

    [Theory]
    [InlineData("kurwa", "kurw")]
    [InlineData("wkurwiony", "kurw")]
    [InlineData("chujowy", "chuj")]
    [InlineData("hujowo", "chuj")]
    [InlineData("pierdole", "pierd")]
    [InlineData("jprdl", "pierd")]
    [InlineData("jpdl", "pierd")]
    [InlineData("zajebiscie", "jeb")]
    [InlineData("pizda", "pizd")]
    [InlineData("gowno", "gown")]
    [InlineData("dupa", "dup")]
    [InlineData("dupie", "dup")]
    [InlineData("fucking", "fuck")]
    [InlineData("shit", "fuck")]
    [InlineData("wtf", "fuck")]
    [InlineData("kot", null)]
    [InlineData("dupleks", null)]
    [InlineData("duplikat", null)]
    [InlineData("serwer", null)]
    public void SwearRoot_FindsTheRootOfASwear_AndLeavesInnocentWordsAlone(string folded, string? root)
    {
        Assert.Equal(root, WrappedText.SwearRoot(folded));
    }

    [Theory]
    [InlineData("pedal", true)]
    [InlineData("zydzi", true)]
    [InlineData("down", true)]
    [InlineData("download", false)]
    [InlineData("kot", false)]
    public void IsSlur_FlagsWordsNoSlideMayShow(string folded, bool slur)
    {
        Assert.Equal(slur, WrappedText.IsSlur(folded));
    }

    [Theory]
    [InlineData("depresja", true)]
    [InlineData("depresyjne", true)]
    [InlineData("umarl", true)]
    [InlineData("zmarl", true)]
    [InlineData("umrze", true)]
    [InlineData("zmarnowac", false)]
    [InlineData("rak", true)]
    [InlineData("rakiem", true)]
    [InlineData("rakieta", false)]
    [InlineData("zachorowal", true)]
    [InlineData("psychoterapia", true)]
    [InlineData("rozwiedli", true)]
    [InlineData("rozwiodl", true)]
    [InlineData("dlugu", true)]
    [InlineData("dlugopis", false)]
    [InlineData("kot", false)]
    public void IsSensitive_FlagsAMessageByOneWord(string folded, bool sensitive)
    {
        Assert.Equal(sensitive, WrappedText.IsSensitive(["dzisiaj", folded]));
    }

    [Fact]
    public void WordLists_StopWordsAndShowableWords()
    {
        Assert.True(WrappedText.IsStopWord("sie"));
        Assert.True(WrappedText.IsStopWord("the"));
        Assert.False(WrappedText.IsStopWord("factorio"));

        // The ones glued or misspelled the usual way are the same function words.
        Assert.True(WrappedText.IsStopWord("zamiast"));
        Assert.True(WrappedText.IsStopWord("takiego"));
        Assert.True(WrappedText.IsStopWord("jusz"));
        Assert.True(WrappedText.IsStopWord("wogole"));

        Assert.True(WrappedText.IsWord("kot"));
        Assert.False(WrappedText.IsWord("ok"));
        Assert.False(WrappedText.IsWord("kot1"));
    }

    [Fact]
    public void DiacriticPairs_AreTheSameWordWithAndWithoutTheDiacritic_BothWays()
    {
        Assert.NotEmpty(WrappedText.DiacriticPairs);
        Assert.Equal(WrappedText.DiacriticPairs.Count, WrappedText.DiacriticProper.Count);

        foreach (var (bare, proper) in WrappedText.DiacriticPairs)
        {
            Assert.NotEqual(bare, proper);
            Assert.Equal(bare, WrappedText.Fold(proper));
            Assert.Equal(bare, WrappedText.Fold(bare));
            Assert.Equal(bare, WrappedText.DiacriticProper[proper]);
        }
    }

    [Fact]
    public void Corpus_AWordCountsOncePerMessage_AndDeletedOrBotAimedMessagesNotAtAll()
    {
        var data = new WrappedTestData().User(1, "ala").User(2, "bob").Channel(10, "ogolny");
        var at = WrappedTestData.Local(2025, 3, 10);
        data.Message(1, 10, at, "kot kot kot pies");
        data.Message(1, 10, at.AddMinutes(1), "kot");
        data.Message(2, 10, at.AddMinutes(2), "Kot i żółw");
        data.Message(2, 10, at.AddMinutes(3), "kot usunięty", deleted: true);
        data.Message(2, 10, at.AddMinutes(4), "kot do bota", toBot: true);
        data.Message(2, 10, at.AddMinutes(5), "<:pepe:1>");

        var corpus = WrappedCorpus.Build(data.Build().Messages);

        Assert.Equal(3, corpus.Words["kot"]);
        Assert.Equal(1, corpus.Words["pies"]);
        Assert.Equal(1, corpus.Words["zolw"]);
        Assert.False(corpus.Words.ContainsKey("usuniety"));
        Assert.False(corpus.Words.ContainsKey("bota"));
        Assert.Equal(2, corpus.ByAuthor[1]["kot"]);
        Assert.Equal(1, corpus.ByAuthor[2]["kot"]);

        // Totals are distinct words per message: 2 + 1 for Ala, 3 for Bob.
        Assert.Equal(3, corpus.AuthorTotals[1]);
        Assert.Equal(3, corpus.AuthorTotals[2]);
        Assert.Equal(6, corpus.Total);
        Assert.Equal([1UL, 2UL], corpus.AuthorsOf["kot"].Order());
        Assert.Equal([2UL], corpus.AuthorsOf["zolw"]);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(99, false)]
    public void Corpus_CommonWords_NeedFourRegulars_AndSevenInTenOfThemUsingTheWord(int messagesOfTheFourth, bool expectCommon)
    {
        var data = new WrappedTestData().Channel(10, "ogolny");
        var at = WrappedTestData.Local(2025, 3, 10);
        for (ulong author = 1; author <= 4; author++)
        {
            data.User(author, "u" + author);
            var count = author == 4 ? messagesOfTheFourth : 100;

            // Two counted words per message (three for the first two authors): 200 make a regular.
            var prefix = author switch
            {
                1 or 2 => "wspolne dwojka",
                3 => "wspolne",
                _ => "osobne",
            };
            var who = author;
            data.Messages(author, 10, at, count, TimeSpan.FromMinutes(1), i => $"{prefix} u{who}x{i}");
        }

        var common = WrappedCorpus.Build(data.Build().Messages).CommonWords();

        // "wspolne" is used by three of the four regulars, "dwojka" by two, "osobne" by one.
        Assert.Equal(expectCommon ? ["wspolne"] : [], common.Order());
    }

    [Fact]
    public void LogOdds_IsZeroForEqualRates_AndChangesSignWithTheSides()
    {
        Assert.Equal(0, WrappedCorpus.LogOdds(10, 1000, 10, 1000, 20, 2000), 9);

        var mine = WrappedCorpus.LogOdds(40, 1000, 10, 5000, 50, 6000);
        var theirs = WrappedCorpus.LogOdds(10, 5000, 40, 1000, 50, 6000);
        Assert.True(mine > 1.96);
        Assert.Equal(-mine, theirs, 9);
    }

    [Fact]
    public void LogOdds_GrowsWithTheOwnCount_AndARareWordStaysBelowAFrequentOne()
    {
        double[] rising =
        [
            WrappedCorpus.LogOdds(10, 1000, 5, 1000, 100, 10_000),
            WrappedCorpus.LogOdds(20, 1000, 5, 1000, 100, 10_000),
            WrappedCorpus.LogOdds(40, 1000, 5, 1000, 100, 10_000),
        ];
        Assert.True(rising[0] > 0);
        Assert.True(rising[0] < rising[1] && rising[1] < rising[2]);

        // Nobody else uses either word. Three uses are enough to be significant (the half count on
        // top of the prior), but nowhere near what sixty uses say.
        var rare = WrappedCorpus.LogOdds(3, 1000, 0, 5000, 3, 6000);
        var frequent = WrappedCorpus.LogOdds(60, 1000, 0, 5000, 60, 6000);
        Assert.InRange(rare, 1.96, 3);
        Assert.True(frequent > 3 * rare);
    }

    [Theory]
    [InlineData("xd", true)]
    [InlineData("xddd", true)]
    [InlineData("haha", true)]
    [InlineData("hahah", true)]
    [InlineData("ahaha", true)]
    [InlineData("hehe", true)]
    [InlineData("lol", true)]
    [InlineData("looool", true)]
    [InlineData("lmao", true)]
    [InlineData("kek", true)]
    [InlineData("kekw", true)]
    [InlineData("beka", true)]
    [InlineData("aha", false)]
    [InlineData("ha", false)]
    [InlineData("kot", false)]
    public void IsLaughWord_KnowsALaughFromAWord(string folded, bool laugh)
    {
        Assert.Equal(laugh, WrappedCorpus.IsLaughWord(folded));
    }

    [Theory]
    [InlineData(1, "wiadomość")]
    [InlineData(2, "wiadomości")]
    [InlineData(4, "wiadomości")]
    [InlineData(22, "wiadomości")]
    [InlineData(24, "wiadomości")]
    [InlineData(102, "wiadomości")]
    [InlineData(0, "wiadomości_wiele")]
    [InlineData(5, "wiadomości_wiele")]
    [InlineData(11, "wiadomości_wiele")]
    [InlineData(12, "wiadomości_wiele")]
    [InlineData(14, "wiadomości_wiele")]
    [InlineData(21, "wiadomości_wiele")]
    [InlineData(25, "wiadomości_wiele")]
    [InlineData(112, "wiadomości_wiele")]
    [InlineData(-1, "wiadomość")]
    [InlineData(-3, "wiadomości")]
    public void Polish_Plural_FollowsTheLastDigits(long count, string expected)
    {
        Assert.Equal(expected, WrappedPolish.Plural(count, "wiadomość", "wiadomości", "wiadomości_wiele"));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1234, "1234")]
    [InlineData(9999, "9999")]
    [InlineData(10_000, "10 000")]
    [InlineData(12_345, "12 345")]
    [InlineData(1_234_567, "1 234 567")]
    [InlineData(-12_345, "-12 345")]
    public void Polish_Number_GroupsThousandsFromFiveDigitsUp(long value, string spaced)
    {
        Assert.Equal(spaced.Replace(" ", Nbsp), WrappedPolish.Number(value));
    }

    [Theory]
    [InlineData(3.5, "3,5")]
    [InlineData(3.0, "3")]
    [InlineData(3.04, "3")]
    [InlineData(9.96, "10")]
    [InlineData(0.3, "0,3")]
    [InlineData(-0.5, "-0,5")]
    [InlineData(-2.5, "-2,5")]
    [InlineData(12_345.6, "12 345,6")]
    public void Polish_Decimal_HasOneDecimalWithAComma_AndNoCommaZero(double value, string spaced)
    {
        Assert.Equal(spaced.Replace(" ", Nbsp), WrappedPolish.Decimal(value));
    }

    [Fact]
    public void Polish_PercentCountAndHours_AreWrittenWithNoBreakSpaces()
    {
        Assert.Equal("37%", WrappedPolish.Percent(0.374));
        Assert.Equal("100%", WrappedPolish.Percent(1));
        Assert.Equal("0%", WrappedPolish.Percent(0));

        Assert.Equal($"1{Nbsp}wiadomość", WrappedPolish.Count(1, "wiadomość", "wiadomości", "wiadomości"));
        Assert.Equal($"5{Nbsp}dni", WrappedPolish.Count(5, "dzień", "dni", "dni"));
        Assert.Equal($"22{Nbsp}razy", WrappedPolish.Count(22, "raz", "razy", "razy"));
        Assert.Equal($"12{Nbsp}345{Nbsp}wiadomości", WrappedPolish.Count(12_345, "wiadomość", "wiadomości", "wiadomości"));
        Assert.Equal($"3,5{Nbsp}godz.", WrappedPolish.Hours(3.5));
    }
}
