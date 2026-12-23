using System.Text.Encodings.Web;
using System.Text.Json;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Dtos;
using DiscordEventService.Services.Wrapped;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DiscordEventService.Tests;

// The counting rules a slide depends on, on hand-built datasets: what a game is, what may be a
// hit or a word of the year, who a story may be about. No database.
public sealed class WrappedCalculatorTests
{
    private const ulong Ala = 1;
    private const ulong Bob = 2;
    private const ulong Cyd = 3;
    private const ulong Dan = 4;
    private const ulong Ewa = 5;
    private const ulong General = 100;
    private const ulong Memes = 101;
    private const ulong VoiceRoom = 200;

    // An account that is ahead of everybody in everything (WithALeader). Its id is long enough to
    // be found in a story's JSON without matching a count or a date.
    private const ulong Zed = 987_654_321_987;
    private const string ZedNick = "Stary Zed";

    // Polish letters as they are, so a name can be searched for in the JSON.
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Theory]
    [InlineData("HELLDIVERS™ 2", "Helldivers 2")]
    [InlineData("Baldur's Gate 3 (2560x1440) - (Vulkan) - (4 + 4 WT)", "Baldur's Gate III")]
    [InlineData("Grand Theft Auto V Legacy", "Grand Theft Auto V Enhanced")]
    [InlineData("The Elder Scrolls V: Skyrim Special Edition", "The Elder Scrolls V: Skyrim - Special Edition")]
    [InlineData("Sekiro: Shadows Die Twice - Game of the Year Edition", "Sekiro: Shadows Die Twice")]
    [InlineData("Borderlands GOTY Enhanced", "Borderlands")]
    [InlineData("AION 2 with Medal", "AION 2 Playtest")]
    [InlineData("osu!(lazer)", "osu!")]
    [InlineData("over the hill Demo", "over the hill")]
    [InlineData("Call of Duty®: Modern Warfare 4", "Call of Duty: Modern Warfare 4")]
    [InlineData("StoneBlock 4", "Minecraft")]
    [InlineData("All The Mods 10", "Ogulniega Minecraft")]
    [InlineData("Lunar Client", "minecraft")]
    [InlineData("Legends of Idleon MMO", "IdleOn")]
    [InlineData("tModLoader", "Terraria")]
    [InlineData("bg3", "Baldur's Gate III")]
    public void GameKey_ClientAdditionsNumbersAndEditions_AreOneGame(string one, string other) =>
        Assert.Equal(WrappedActivityStats.Key(one), WrappedActivityStats.Key(other));

    [Theory]
    [InlineData("Grand Theft Auto IV", "Grand Theft Auto V")]
    [InlineData("Diablo IV", "Diablo II: Resurrected")]
    [InlineData("Minecraft Dungeons", "Minecraft")]
    [InlineData("Hogwarts Legacy", "Hogwarts")]
    [InlineData("The Witcher 3: Wild Hunt", "The Witcher 2: Assassins of Kings - Enhanced Edition")]
    public void GameKey_DifferentGames_StayApart(string one, string other) =>
        Assert.NotEqual(WrappedActivityStats.Key(one), WrappedActivityStats.Key(other));

    [Theory]
    [InlineData("Baldur's Gate 3 (2560x1440) - (Vulkan) - (4 + 4 WT)", "Baldur's Gate 3")]
    [InlineData("Gothic 1 Remake - Demo (Nyras Prologue)", "Gothic 1 Remake")]
    [InlineData("Path of Exile 2 with Medal", "Path of Exile 2")]
    [InlineData("Assetto Corsa (CM)", "Assetto Corsa")]
    [InlineData("(untitled)", "(untitled)")]
    public void GameClean_DropsWhatAClientAddsToTheTitle(string raw, string clean) =>
        Assert.Equal(clean, WrappedActivityStats.Clean(raw));

    [Fact]
    public void Games_LaunchersToolsAndStatusLines_AreNotGames()
    {
        var day = WrappedTestData.Local(2026, 3, 1, 18);
        var data = People(new WrappedTestData());
        string[] junk = ["CurseForge", "Playing 3/10", "/help | carl.gg", "chop — main.go", "Lossless Scaling", "Towns and Kingdoms EU"];
        for (var i = 0; i < junk.Length; i++)
            data.Activity(Ala, junk[i], day.AddDays(i), 5);
        data.Activity(Ala, "Valheim", day.AddDays(10), 3);
        data.Activity(Ala, "StoneBlock 4", day.AddDays(11), 2).Activity(Ala, "Minecraft", day.AddDays(12), 4);

        var games = data.For(WrappedTestData.Year(2026)).Activity.Games(Ala);

        Assert.NotNull(games);
        Assert.Equal(["Minecraft", "Valheim"], games.Top.Select(g => g.Name));
        Assert.Equal(6, games.Top[0].ActiveHours);
        Assert.Equal(2, games.Games);
    }

    [Fact]
    public void Hit_APingOfARoleOrOfEverybody_IsNotAHit_AndAnEmptyMessageNeedsAnImage()
    {
        var at = WrappedTestData.Local(2026, 4, 1);
        var data = People(new WrappedTestData());
        var poll = data.Message(Ala, General, at, "<@&555> gramy dziś? kciuk jak tak");
        var ping = data.Message(Ala, General, at.AddMinutes(1), "@everyone sprzedam opla");
        var bare = data.Message(Ala, General, at.AddMinutes(2), string.Empty, attachments: true);
        var joke = data.Message(Ala, General, at.AddMinutes(3), "komendą zastępuję ogień powietrzem");
        foreach (var reactor in new[] { Bob, Cyd, Dan, Ewa })
            data.React(poll, reactor).React(ping, reactor).React(bare, reactor);
        data.React(joke, Bob).React(joke, Cyd).React(joke, Dan);

        var hit = data.For(WrappedTestData.Year(2026)).Social.Hit(Ala);
        Assert.Equal(joke.Id, hit?.MessageId);
        Assert.Equal(3, hit?.Reactors);

        // The same picture once the meme index knows it: now there is something to show.
        var indexed = data.Meme(bare, "hash").For(WrappedTestData.Year(2026)).Social.Hit(Ala);
        Assert.Equal(bare.Id, indexed?.MessageId);
        Assert.NotNull(indexed?.MemeAttachmentId);
    }

    [Fact]
    public void ServerWords_TheWordOfTheYear_IsATopicOfThisYear_NotAnInfinitive()
    {
        var (data, authors, _, now) = TwoYearsOfFiller();

        // This year's own: an infinitive from four people, and two topics from three people each.
        for (var i = 0; i < 12; i++)
            data.Message(authors[i % 4], General, now.AddDays(i).AddMinutes(1), "daj znać");
        for (var i = 0; i < 9; i++)
            data.Message(authors[i % 3], General, now.AddDays(i).AddMinutes(2), "znowu rollback");
        for (var i = 0; i < 6; i++)
            data.Message(authors[1 + (i % 3)], General, now.AddDays(i).AddMinutes(3), "dzisiaj valheim");

        var words = data.For(WrappedTestData.Year(2026)).Text.ServerWords();

        Assert.NotNull(words);
        Assert.Equal("rollback", words.WordOfYear);
        Assert.Equal(9, words.WordOfYearMessages);
        Assert.Equal(3, words.WordOfYearAuthors);
        Assert.Equal(["valheim"], words.WordOfYearRunnersUp);

        // The whole history has no "other years" to stand out from.
        var all = data.For(WrappedTestData.AllTime).Text.ServerWords();
        Assert.Null(all?.WordOfYear);
        Assert.Empty(all?.WordOfYearRunnersUp ?? []);
    }

    // The year's most typical word is how people talked, not what about: a verb form, told by
    // another form of the same verb the server has used (otherForm, once, last year), or a word
    // for when and how. The topic behind it wins.
    [Theory]
    [InlineData("dostał", "dostać")]
    [InlineData("dostal", "dostac")]
    [InlineData("widziala", "widziec")]
    [InlineData("zrobili", "zrobić")]
    [InlineData("oddajcie", null)]
    [InlineData("robicie", "robi")]
    [InlineData("widzieliście", null)]
    [InlineData("wzielyscie", null)]
    [InlineData("zrobilismy", null)]
    [InlineData("zniszczył", null)]
    [InlineData("skończyło", null)]
    [InlineData("ogarnął", null)]
    [InlineData("zaczęli", null)]
    [InlineData("zepsuł", "zepsuli")]
    [InlineData("widział", "widzieli")]
    [InlineData("zgadzam", "zgadza")]
    [InlineData("spóźnię", "spóźnić")]
    [InlineData("liczę", "liczyć")]
    [InlineData("jedziemy", "jedzie")]
    [InlineData("gramy", "gra")]
    [InlineData("grajmy", "graj")]
    [InlineData("najlepszego", null)]
    [InlineData("największa", null)]
    [InlineData("chętni", null)]
    [InlineData("robic", "robil")]
    [InlineData("chodzi", "chodzić")]
    [InlineData("słyszy", "słyszeć")]
    [InlineData("ostatnio", null)]
    [InlineData("normalnie", null)]
    [InlineData("zmienia", "zmieniam")]
    [InlineData("wygra", "wygrasz")]
    [InlineData("wygrała", "wygram")]
    [InlineData("liczy", "liczył")]
    [InlineData("wierzy", "wierzyła")]
    [InlineData("zmieniają", "zmieniasz")]
    [InlineData("robią", "robisz")]
    [InlineData("liczą", "liczysz")]
    [InlineData("myślą", "myślisz")]
    [InlineData("rozumiem", "rozumiesz")]
    [InlineData("znac", "znać")]
    [InlineData("pracuje", "pracować")]
    [InlineData("czekaj", "czeka")]
    [InlineData("leci", null)]
    [InlineData("dali", null)]
    [InlineData("gram", null)]
    [InlineData("poszło", null)]
    [InlineData("podobnie", null)]
    [InlineData("zamiast", null)]
    [InlineData("takiego", null)]
    [InlineData("jusz", null)]
    [InlineData("prawda", null)]
    [InlineData("poprzednia", null)]
    [InlineData("niedzieli", null)]
    [InlineData("weekend", null)]
    [InlineData("grudnia", null)]
    [InlineData("residentsleeper", null)]
    public void ServerWords_AVerbFormOrAFillerWord_IsNotTheWordOfTheYear(string howPeopleTalk, string? otherForm)
    {
        var (data, authors, last, now) = TwoYearsOfFiller();
        if (otherForm is not null)
            data.Message(Ala, General, last.AddMinutes(7), $"{otherForm} to");
        for (var i = 0; i < 12; i++)
            data.Message(authors[i % 4], General, now.AddDays(i).AddMinutes(1), $"{howPeopleTalk} to");
        for (var i = 0; i < 9; i++)
            data.Message(authors[i % 3], General, now.AddDays(i).AddMinutes(2), "znowu rollback");

        var words = data.For(WrappedTestData.Year(2026)).Text.ServerWords();

        Assert.Equal("rollback", words?.WordOfYear);
        Assert.Empty(words?.WordOfYearRunnersUp ?? []);
    }

    // The other side of the same rule: an ending is not enough. "finał" is no past tense, "świecie"
    // no imperative and "mody" no present tense, as long as the server never used such a verb.
    // "playliście" is where a "playlista" (said once, last year) is, not what somebody did, and
    // "seriali" is many of a "serial", not what they did.
    [Theory]
    [InlineData("finał", null)]
    [InlineData("kanal", null)]
    [InlineData("świecie", null)]
    [InlineData("mody", null)]
    [InlineData("pomoc", null)]
    [InlineData("playliście", "playlista")]
    [InlineData("serial", "seriali")]
    [InlineData("tytuł", "tytuły")]
    [InlineData("spam", "spać")]
    [InlineData("ładowarkę", "ładowarka")]
    [InlineData("filmy", "film")]
    [InlineData("reklamy", "reklama")]
    [InlineData("znajomy", "znajo")]
    [InlineData("palmy", "pal")]
    [InlineData("najemnicy", null)]
    [InlineData("kawa", "kawał")]
    [InlineData("meta", "metal")]
    [InlineData("praca", "pracować")]
    [InlineData("sery", "serial")]
    [InlineData("światło", "świat")]
    [InlineData("pamięć", null)]
    [InlineData("jakość", null)]
    [InlineData("nocą", "noc")]
    [InlineData("meczem", "mecze")]
    [InlineData("zwyczaj", null)]
    [InlineData("gra", "grasz")]
    [InlineData("anime", null)]
    [InlineData("kubek", null)]
    [InlineData("ark", null)]
    [InlineData("dark", null)]
    public void ServerWords_ANounThatOnlyEndsLikeAVerb_CanBeTheWordOfTheYear(string noun, string? otherForm)
    {
        var (data, authors, last, now) = TwoYearsOfFiller();
        if (otherForm is not null)
            data.Message(Ala, General, last.AddMinutes(7), $"{otherForm} to");
        for (var i = 0; i < 12; i++)
            data.Message(authors[i % 4], General, now.AddDays(i).AddMinutes(1), $"{noun} to");
        for (var i = 0; i < 9; i++)
            data.Message(authors[i % 3], General, now.AddDays(i).AddMinutes(2), "znowu rollback");

        var words = data.For(WrappedTestData.Year(2026)).Text.ServerWords();

        Assert.Equal(noun, words?.WordOfYear);
        Assert.Equal(["rollback"], words?.WordOfYearRunnersUp);
    }

    // Whose it is or who it was with is no topic either: "u Tomka", "z Bartkiem", "dla Oli". Nor
    // is an emote typed out by its name, or a command to a bot.
    [Theory]
    [InlineData("kuby")]
    [InlineData("wiktorowi")]
    [InlineData("tomka")]
    [InlineData("bartkiem")]
    [InlineData("maćka")]
    [InlineData("pawła")]
    [InlineData("magdzie")]
    [InlineData("mati")]
    [InlineData("wery")]
    [InlineData("szymka")]
    [InlineData("oli")]
    [InlineData("ali")]
    [InlineData(":joy:")]
    [InlineData("gd:stats")]
    public void ServerWords_ANameAnEmoteOrACommand_IsNotTheWordOfTheYear(string typed)
    {
        var (data, authors, _, now) = TwoYearsOfFiller();
        for (var i = 0; i < 12; i++)
            data.Message(authors[i % 4], General, now.AddDays(i).AddMinutes(1), $"{typed} to");
        for (var i = 0; i < 9; i++)
            data.Message(authors[i % 3], General, now.AddDays(i).AddMinutes(2), "znowu rollback");

        var words = data.For(WrappedTestData.Year(2026)).Text.ServerWords();

        Assert.Equal("rollback", words?.WordOfYear);
        Assert.Empty(words?.WordOfYearRunnersUp ?? []);
    }

    // The year was about "minecraft", whatever case people put it in: the slide names the word by
    // the form a dictionary lists, when the server's history knows that form (listed, so many
    // times last year; "w pracy" is said far more than "praca", so a few are enough). A guess that
    // is not made unless it is safe: "pracy" has no "prac" next to it, "życie" is no case of "żyć"
    // or of "żyto", "świecie" none of "święta", "granie" none of "grana", "prace" may be many of
    // them, and a word in "-a" may be the listed form itself: "nuta" next to a few "nut".
    [Theory]
    [InlineData("minecrafta", "minecraft", 20, "minecraft")]
    [InlineData("valheima", "valheim", 20, "valheim")]
    [InlineData("serwerze", "serwer", 20, "serwer")]
    [InlineData("discordzie", "discord", 20, "discord")]
    [InlineData("czacie", "czat", 20, "czat")]
    [InlineData("siatkówce", "siatkówka", 20, "siatkówka")]
    [InlineData("drodze", "droga", 20, "droga")]
    [InlineData("kotem", "kot", 20, "kot")]
    [InlineData("filmie", "film", 20, "film")]
    [InlineData("memów", "mem", 20, "mem")]
    [InlineData("grę", "gra", 20, "gra")]
    [InlineData("pracę", "praca", 20, "praca")]
    [InlineData("prace", "praca", 20, "prace")]
    [InlineData("pracy", "pracować", 20, "pracy")]
    [InlineData("życie", "żyć", 20, "życie")]
    [InlineData("minecrafta", "minecraft", 5, "minecrafta")]
    [InlineData("nuta", "nut", 5, "nuta")]
    [InlineData("pracy", "praca", 3, "praca")]
    [InlineData("domu", "dom", 3, "dom")]
    [InlineData("domu", "dom", 1, "domu")]
    [InlineData("trasie", "trasa", 20, "trasa")]
    [InlineData("akcji", "akcja", 20, "akcja")]
    [InlineData("ziemi", "ziemia", 3, "ziemia")]
    [InlineData("gry", "gra", 20, "gra")]
    [InlineData("grach", "gra", 20, "gra")]
    [InlineData("życie", "żyto", 20, "życie")]
    [InlineData("świecie", "święta", 20, "świecie")]
    [InlineData("granie", "grana", 20, "granie")]
    public void ServerWords_TheWordOfTheYear_IsNamedByItsDictionaryForm_WhenTheHistoryKnowsIt(
        string typed, string listed, int listedTimes, string shown)
    {
        var (data, authors, last, now) = TwoYearsOfFiller();
        for (var i = 0; i < listedTimes; i++)
            data.Message(authors[i % 4], General, last.AddDays(i).AddMinutes(7), $"{listed} to");
        for (var i = 0; i < 12; i++)
            data.Message(authors[i % 4], General, now.AddDays(i).AddMinutes(1), $"{typed} to");
        for (var i = 0; i < 9; i++)
            data.Message(authors[i % 3], General, now.AddDays(i).AddMinutes(2), "znowu rollback");

        var words = data.For(WrappedTestData.Year(2026)).Text.ServerWords();

        Assert.Equal(shown, words?.WordOfYear);
        Assert.Equal(["rollback"], words?.WordOfYearRunnersUp);
    }

    // "mody" may be many of a "mod" or a case of "moda". The server's history decides, and
    // "moda" has to be well ahead: next to a "mod" said half as often it is "tego moda", a case
    // itself, and "modów" speaks for "mod" too, since fashion has no such form.
    [Theory]
    [InlineData(10, 15, 0, "mod")]
    [InlineData(3, 20, 0, "moda")]
    [InlineData(0, 20, 0, "moda")]
    [InlineData(0, 20, 30, "moda")]
    [InlineData(10, 0, 0, "mod")]
    [InlineData(3, 17, 11, "mod")]
    public void ServerWords_AWordWithTwoDictionaryForms_TakesTheOneTheServerMeans(int bare, int withA, int plural, string shown)
    {
        var (data, authors, last, now) = TwoYearsOfFiller();
        for (var i = 0; i < plural; i++)
            data.Message(authors[i % 4], General, last.AddDays(i).AddMinutes(6), "modów to");
        for (var i = 0; i < bare; i++)
            data.Message(authors[i % 4], General, last.AddDays(i).AddMinutes(7), "mod to");
        for (var i = 0; i < withA; i++)
            data.Message(authors[i % 4], General, last.AddDays(i).AddMinutes(8), "moda to");
        for (var i = 0; i < 12; i++)
            data.Message(authors[i % 4], General, now.AddDays(i).AddMinutes(1), "mody to");
        for (var i = 0; i < 9; i++)
            data.Message(authors[i % 3], General, now.AddDays(i).AddMinutes(2), "znowu rollback");

        var words = data.For(WrappedTestData.Year(2026)).Text.ServerWords();

        Assert.Equal(shown, words?.WordOfYear);
    }

    [Fact]
    public void ServerWords_TheWordOfTheYear_CountsItsDictionaryFormWithIt()
    {
        var (data, authors, last, now) = TwoYearsOfFiller();
        for (var i = 0; i < 20; i++)
            data.Message(authors[i % 4], General, last.AddDays(i).AddMinutes(7), "minecraft to");
        for (var i = 0; i < 12; i++)
            data.Message(authors[i % 4], General, now.AddDays(i).AddMinutes(1), "minecrafta to");
        for (var i = 0; i < 3; i++)
            data.Message(Ewa, General, now.AddDays(i).AddMinutes(5), "minecraft to");
        for (var i = 0; i < 9; i++)
            data.Message(authors[i % 3], General, now.AddDays(i).AddMinutes(2), "znowu rollback");

        var words = data.For(WrappedTestData.Year(2026)).Text.ServerWords();

        Assert.Equal("minecraft", words?.WordOfYear);
        Assert.Equal(15, words?.WordOfYearMessages);
        Assert.Equal(5, words?.WordOfYearAuthors);
        Assert.Equal(["rollback"], words?.WordOfYearRunnersUp);
    }

    // "minecrafta" is new this year, "minecraft" was said as much every year: one case of an old
    // topic is not what the year was about.
    [Fact]
    public void ServerWords_ACaseOfAWordSaidEveryYear_IsNotTheWordOfTheYear()
    {
        var (data, authors, last, now) = TwoYearsOfFiller();
        for (var i = 0; i < 150; i++)
            data.Message(authors[i % 4], General, last.AddDays(i).AddMinutes(7), "minecraft to");
        for (var i = 0; i < 20; i++)
            data.Message(authors[i % 4], General, now.AddDays(i).AddMinutes(5), "minecraft to");
        for (var i = 0; i < 12; i++)
            data.Message(authors[i % 4], General, now.AddDays(i).AddMinutes(1), "minecrafta to");
        for (var i = 0; i < 9; i++)
            data.Message(authors[i % 3], General, now.AddDays(i).AddMinutes(2), "znowu rollback");

        var words = data.For(WrappedTestData.Year(2026)).Text.ServerWords();

        Assert.Equal("rollback", words?.WordOfYear);
        Assert.Empty(words?.WordOfYearRunnersUp ?? []);
    }

    // A month's word is what several people talked about that month. Not a word for when
    // ("niedzieli"), not one person's word that somebody else repeated once ("kalafior", 8 of 9),
    // and it is named like the word of the year: "na serwerze" is about the "serwer".
    [Fact]
    public void ServerWords_TheWordOfAMonth_IsATopicPeopleShared_NamedByItsDictionaryForm()
    {
        var data = People(new WrappedTestData());
        ulong[] authors = [Ala, Bob, Cyd, Dan];
        var last = WrappedTestData.Local(2025, 2, 1);
        var now = WrappedTestData.Local(2026, 2, 1);
        for (var i = 0; i < 1000; i++)
        {
            // Four a day: this year's run from February into October.
            data.Message(authors[i % 4], General, last.AddHours(i * 6), $"lorem{i % 40} ipsum{i % 35} dolor{i % 30}");
            data.Message(authors[i % 4], General, now.AddHours(i * 6), $"lorem{i % 40} ipsum{i % 35} dolor{i % 30}");
        }

        for (var i = 0; i < 20; i++)
            data.Message(authors[i % 4], General, last.AddDays(i).AddMinutes(7), "serwer to");

        var february = WrappedTestData.Local(2026, 2, 3);
        for (var i = 0; i < 9; i++)
            data.Message(authors[i % 3], General, february.AddDays(i).AddMinutes(1), "w niedzieli to");
        for (var i = 0; i < 8; i++)
            data.Message(Ala, General, february.AddDays(i).AddMinutes(2), "kalafior to");
        data.Message(Bob, General, february.AddMinutes(3), "kalafior to");
        for (var i = 0; i < 6; i++)
            data.Message(authors[i % 3], General, february.AddDays(i).AddMinutes(4), "valheim to");

        var march = WrappedTestData.Local(2026, 3, 3);
        for (var i = 0; i < 6; i++)
            data.Message(authors[i % 2], General, march.AddDays(i).AddMinutes(1), "na serwerze to");

        var months = data.For(WrappedTestData.Year(2026)).Text.ServerWords()?.MonthWords;

        Assert.NotNull(months);
        Assert.Equal(12, months.Count);
        Assert.Equal("valheim", months[1]);
        Assert.Equal("serwer", months[2]);
        Assert.All(months.Where((_, month) => month is not (1 or 2)), Assert.Null);
    }

    // Somebody's own words are what they say and others do not: a thing ("kalafior"), not how they
    // talk ("zmienia" next to "zmieniam", "dali"), whose it was ("mati", "tomka"), an emote typed
    // out by its name or a command.
    [Fact]
    public void Words_SomebodysOwnWords_AreThings_NotVerbsNamesEmotesOrCommands()
    {
        var data = People(new WrappedTestData());
        ulong[] authors = [Ala, Bob, Cyd, Dan];
        var start = WrappedTestData.Local(2026, 2, 1);
        for (var i = 0; i < 1000; i++)
            data.Message(authors[i % 4], General, start.AddHours(i * 6), $"lorem{i % 40} ipsum{i % 35} dolor{i % 30}");
        data.Message(Bob, General, start.AddMinutes(9), "zmieniam to");

        string[] typed = ["kalafior", "zmienia", "dali", "mati", "tomka", ":joy:", "joy", "okey", "przepraszam"];
        for (var i = 0; i < typed.Length; i++)
        {
            for (var day = 0; day < 6; day++)
                data.Message(Ala, General, start.AddDays(day).AddMinutes(10 + i), $"{typed[i]} to");
        }

        for (var day = 0; day < 6; day++)
            data.Message(Ala, General, start.AddDays(day).AddMinutes(20), "gd:stats");

        var words = data.For(WrappedTestData.Year(2026)).Text.Words(Ala);

        Assert.NotNull(words);
        Assert.Equal(["kalafior"], words.Signature.Select(w => w.Word));
    }

    // Somebody's own word is named like the word of the year: "grę" is "gra", and it is listed once.
    [Fact]
    public void Words_SomebodysOwnWord_IsNamedByItsDictionaryForm()
    {
        var data = People(new WrappedTestData());
        ulong[] authors = [Ala, Bob, Cyd, Dan];
        var start = WrappedTestData.Local(2026, 2, 1);
        for (var i = 0; i < 1000; i++)
            data.Message(authors[i % 4], General, start.AddHours(i * 6), $"lorem{i % 40} ipsum{i % 35} dolor{i % 30}");
        for (var day = 0; day < 8; day++)
            data.Message(Ala, General, start.AddDays(day).AddMinutes(10), "w grę to");
        for (var day = 0; day < 6; day++)
            data.Message(Ala, General, start.AddDays(day).AddMinutes(11), "ta gra to");

        var words = data.For(WrappedTestData.Year(2026)).Text.Words(Ala);

        Assert.Equal(["gra"], words?.Signature.Select(w => w.Word));
    }

    // A quote keeps its custom emotes: the text names them the way people read them and the slide
    // gets what it needs to draw each one, once.
    [Fact]
    public void Quote_CustomEmotes_AreNamedInTheText_AndListedForTheSlide()
    {
        var data = People(new WrappedTestData());
        var message = data.Message(Ala, General, WrappedTestData.Local(2026, 4, 1), "<:pepe:123> no siema <a:kekw:456> i znowu <:pepe:123>");
        var plain = data.Message(Ala, General, WrappedTestData.Local(2026, 4, 2), "bez emotek, za to :joy: tekstem");

        var slice = data.For(WrappedTestData.Year(2026)).Slice;

        var quote = slice.Quote(message);
        Assert.Equal(":pepe: no siema :kekw: i znowu :pepe:", quote?.Content);
        Assert.Equal([new WrappedEmoteDto("pepe", 123, false), new WrappedEmoteDto("kekw", 456, true)], quote?.Emotes);
        Assert.Empty(slice.Quote(plain)?.Emotes ?? [new WrappedEmoteDto("none", null, false)]);
    }

    // An award about an emote names it the way people call it and the slide draws it next to the
    // title. A custom one is "Patron janusz", never "Patron :janusz:", which on a slide reads like
    // a template nobody filled in; its reason does not spell the name out a second time.
    [Theory]
    [InlineData("janusz", 777UL, "Patron janusz", "32 z 40 użyć tej emotki to jedna osoba.")]
    [InlineData("👌", null, "Patron 👌", "32 z 40 użyć 👌 to jedna osoba.")]
    public void Awards_ThePatronOfAnEmote_IsNamedWithoutColons_AndCarriesACustomEmote(string emote, ulong? emoteId, string title, string reason)
    {
        var data = People(new WrappedTestData());
        var written = data.Messages(Ala, General, WrappedTestData.Local(2026, 3, 1), 40, TimeSpan.FromHours(5), i => $"zwykła wiadomość numer {i}");
        foreach (var message in written.Take(32))
            data.React(message, Bob, emote, emoteId);
        foreach (var message in written.Skip(32))
            data.React(message, Cyd, emote, emoteId);

        var patron = Assert.Single(data.For(WrappedTestData.Year(2026)).Awards.All, a => a.Key == "patron");

        Assert.Equal(Bob, patron.Member.Id);
        Assert.Equal(title, patron.Title);
        Assert.Equal(reason, patron.Reason);
        Assert.Equal(emoteId is null ? null : new WrappedEmoteDto(emote, emoteId, false), patron.Emote);
    }

    // A thousand ordinary messages last year and two hundred this year, the same filler in both:
    // what a test adds on top is the only thing one year has more of than the other.
    private static (WrappedTestData Data, ulong[] Authors, DateTime LastYear, DateTime ThisYear) TwoYearsOfFiller()
    {
        var data = People(new WrappedTestData());
        ulong[] authors = [Ala, Bob, Cyd, Dan];
        var last = WrappedTestData.Local(2025, 2, 1);
        for (var i = 0; i < 1000; i++)
            data.Message(authors[i % 4], General, last.AddHours(i * 6), $"lorem{i % 40} ipsum{i % 35} dolor{i % 30}");
        var now = WrappedTestData.Local(2026, 2, 1);
        for (var i = 0; i < 200; i++)
            data.Message(authors[i % 4], General, now.AddHours(i * 6), $"lorem{i % 40} ipsum{i % 35} dolor{i % 30}");
        return (data, authors, last, now);
    }

    [Fact]
    public void Words_MessagesToABot_AreNotTheAuthorsVocabulary()
    {
        var at = WrappedTestData.Local(2026, 5, 1);
        var data = People(new WrappedTestData());
        data.Message(Ala, General, at, "!!!play despacito");
        data.Message(Ala, General, at.AddMinutes(1), "despacito to jest hit", toBot: true);
        data.Message(Ala, General, at.AddMinutes(2), "zwykłe zdanie o pogodzie");

        var slice = data.For(WrappedTestData.Year(2026)).Slice;
        var corpus = WrappedCorpus.Build(slice.Messages);

        Assert.Equal(3, slice.Messages.Count);
        Assert.False(corpus.Words.ContainsKey("despacito"));
        Assert.False(corpus.Words.ContainsKey("play"));
        Assert.True(corpus.Words.ContainsKey("pogodzie"));
    }

    [Fact]
    public void Story_ADeletedAccount_CountsInTheVolume_ButGetsNoStoryAndNoPlaceOnAList()
    {
        const ulong Ghost = 66;
        var at = WrappedTestData.Local(2026, 6, 1);
        var data = People(new WrappedTestData()).User(Ghost, "deleted_user_0f0dc4c26c8c");
        data.Messages(Ghost, General, at, 60, TimeSpan.FromHours(3), i => $"duch pisze {i}");
        data.Messages(Ala, General, at.AddMinutes(5), 40, TimeSpan.FromHours(3), i => $"ala odpowiada {i}");

        var errors = new ErrorLog();
        var story = new WrappedStory(data.Build(), WrappedTestData.Year(2026), errors);

        Assert.Equal(100, story.Server.Volume.Messages);
        Assert.Equal(2, story.Server.Volume.Authors);
        Assert.DoesNotContain(story.Server.Members, m => m.Member.Id == Ghost);
        Assert.DoesNotContain(story.Server.Awards, a => a.Member.Id == Ghost);
        Assert.Equal([Ala], story.Server.TopAuthors.Select(a => a.Member.Id));
        Assert.Null(story.Personal(Ghost));

        // Ala is first among the people a list names, out of the two who wrote.
        var ala = story.Personal(Ala);
        Assert.NotNull(ala);
        Assert.Equal((1, 2), (ala.Volume!.Rank, ala.Volume.Authors));
        Assert.Empty(errors.Entries);
    }

    // The same server twice: once the account ahead of everybody is alive, once it is deleted.
    // Alive it holds every place a slide shows, which is what makes the second half a proof:
    // deleted, it is on no list and in no quote, and the totals do not move.
    [Fact]
    public void Story_TheAccountAheadOfEverybody_HoldsEveryPlace_AndNoneOnceItIsDeleted()
    {
        var errors = new ErrorLog();
        var alive = new WrappedStory(WithALeader("zed"), WrappedTestData.Year(2026), errors);
        var deleted = new WrappedStory(WithALeader("deleted_user_0f0dc4c26c8c"), WrappedTestData.Year(2026), errors);

        var server = alive.Server;
        Assert.Equal(Zed, server.TopAuthors[0].Member.Id);
        Assert.Equal(Zed, server.History!.Years[^1].TopAuthor!.Id);
        Assert.Equal(Zed, server.Session!.People[0].Member.Id);
        Assert.Equal(Zed, server.Monologue!.Member.Id);
        Assert.Contains(Zed, new[] { server.Rally!.First.Id, server.Rally.Second.Id });
        Assert.Equal(Zed, server.Hit!.Author.Id);
        Assert.Equal(Zed, server.Reactions!.TopGivers[0].Member.Id);
        Assert.Equal(Zed, server.Reactions.TopReceivers[0].Member.Id);
        Assert.Equal(Zed, server.Reactions.Funniest!.Member.Id);
        Assert.Equal(Zed, server.Reactions.FastestFinger!.Member.Id);
        Assert.Equal(Zed, server.Voice!.TopPeople[0].Member.Id);
        Assert.Equal(Zed, server.Voice.LongestSitting!.Member.Id);
        Assert.Contains(Zed, new[] { server.Voice.TopPair!.First.Id, server.Voice.TopPair.Second.Id });
        Assert.Contains(server.Voice.BiggestGathering!.People, p => p.Id == Zed);
        Assert.Contains(server.Voice.Night!.Lanes, l => l.Member.Id == Zed);
        Assert.Contains(server.Voice.Ritual!.Regulars, p => p.Id == Zed);
        Assert.Equal(Zed, server.Games!.TopPlayer!.Member.Id);
        Assert.Contains(server.Games.Squad!.Players, p => p.Id == Zed);
        Assert.Equal(Zed, server.TopListener!.Member.Id);
        Assert.Equal(Zed, server.Memes!.TopPosters[0].Member.Id);
        Assert.Equal(Zed, server.Memes.Top!.Author.Id);
        Assert.Equal(Zed, server.Bot!.TopAsker!.Member.Id);
        Assert.Equal(["flood", "reactors", "season"], server.Records.Where(r => r.Member?.Id == Zed).Select(r => r.Kind).Order());
        Assert.Contains(server.Members, m => m.Member.Id == Zed);
        Assert.Contains(server.Awards, a => a.Member.Id == Zed);

        var ala = alive.Personal(Ala)!;
        Assert.Equal(Zed, ala.Reactions!.Fan!.Member.Id);
        Assert.Equal(Zed, ala.Reactions.Idol!.Member.Id);
        Assert.Equal(Zed, ala.Conversations!.Summoned!.Id);
        Assert.Equal(Zed, ala.Conversations.FastestResponder!.Member.Id);
        Assert.NotNull(ala.Conversations.Rally);
        Assert.Equal(Zed, ala.Voice!.Partner!.Member.Id);
        Assert.Contains(ala.Voice.Longest!.With, m => m.Id == Zed);
        Assert.Equal(Zed, ala.Games!.CoPlayer!.Member.Id);
        Assert.Equal(Zed, ala.Quirks.MostMentioned!.Member.Id);
        Assert.Contains(ala.People!.Orbit, b => b.Member.Id == Zed);
        Assert.Equal($"@{ZedNick} chodź na valheim, runda 0", ala.Hit!.Content);
        Assert.Equal(2, ala.Volume!.Rank);

        // Deleted: not an id, not a name, not even the stand-in, in the server story or in anybody's.
        var ghostless = deleted.Server;
        string[] traces = [Zed.ToString(System.Globalization.CultureInfo.InvariantCulture), ZedNick, "deleted_user", WrappedSlice.DeletedAccount];
        Assert.Contains(traces[0], JsonSerializer.Serialize(server, Readable));
        foreach (var json in new[] { JsonSerializer.Serialize(ghostless, Readable) }
            .Concat(new[] { Ala, Bob, Cyd, Dan, Ewa }.Select(id => JsonSerializer.Serialize(deleted.Personal(id), Readable))))
        {
            foreach (var trace in traces)
                Assert.DoesNotContain(trace, json);
        }

        Assert.Null(deleted.Personal(Zed));
        Assert.Null(ghostless.Rally);
        Assert.Equal([Dan], ghostless.Voice!.Ritual!.Regulars.Select(p => p.Id));
        Assert.Equal("@ktoś chodź na valheim, runda 0", ghostless.Hit!.Content);
        Assert.Equal(1, deleted.Personal(Ala)!.Volume!.Rank);

        // What is counted stays counted: the volume, the people in the session and on voice.
        Assert.Equal(server.Volume, ghostless.Volume);
        Assert.Equal(server.Session.Authors, ghostless.Session!.Authors);
        Assert.Equal(server.Session.Messages, ghostless.Session.Messages);
        Assert.Equal(server.Voice.People, ghostless.Voice!.People);
        Assert.Equal(server.Voice.PersonHours, ghostless.Voice.PersonHours);
        Assert.Equal(4, ghostless.Voice.BiggestGathering!.Size);
        Assert.Equal(3, ghostless.Voice.BiggestGathering.People.Count);
        Assert.Equal(server.Voice.Night.Peak, ghostless.Voice.Night!.Peak);
        Assert.Equal(server.Games.ActiveHours, ghostless.Games!.ActiveHours);
        Assert.Equal((3, 2), (ghostless.Games.Squad!.Size, ghostless.Games.Squad.Players.Count));
        Assert.Equal(server.Memes.Posted, ghostless.Memes!.Posted);
        Assert.Equal(server.Reactions.Total, ghostless.Reactions!.Total);
        Assert.Equal(alive.Personal(Ala)!.Volume!.Authors, deleted.Personal(Ala)!.Volume!.Authors);

        Assert.Empty(errors.Entries);
    }

    // A fact that has an author keeps the fact and loses the name: the first message of the
    // server was written by an account that is gone.
    [Fact]
    public void Milestones_TheMessageOfADeletedAccount_KeepsItsNumber_WithoutANameOrAQuote()
    {
        var story = new WrappedStory(WithALeader("deleted_user_0f0dc4c26c8c"), WrappedTestData.Year(2025), new ErrorLog());

        var first = Assert.Single(story.Server.Milestones!.Reached, m => m.Number == 1);
        Assert.Equal(new WrappedMemberDto(0, WrappedSlice.DeletedAccount, null), first.Author);
        Assert.Null(first.Quote);
    }

    // No quote of a message with a word like "szpital", also when the message is a meme with a
    // caption: Quotable is the one gate for every slide that shows somebody's words.
    [Theory]
    [InlineData("dziadek na rowerze", true)]
    [InlineData("dziadek w szpitalu", false)]
    [InlineData("dziadek ||w szpitalu||", false)]
    [InlineData("> dziadek w szpitalu\njedzie rower", false)]
    public void Quotes_AMessageWithASensitiveWord_IsNeverShown(string caption, bool shown)
    {
        var data = Everything(People(new WrappedTestData()));
        var meme = data.Message(Ala, Memes, WrappedTestData.Local(2026, 9, 1), caption, attachments: true);
        data.Meme(meme, "hash-of-the-one");
        foreach (var fan in new[] { Bob, Cyd, Dan, Ewa })
            data.React(meme, fan, "😂", addedAtUtc: meme.CreatedAtUtc.AddSeconds(30));

        var story = new WrappedStory(data.Build(), WrappedTestData.Year(2026), new ErrorLog());

        Assert.Equal(shown, story.Server.Memes!.Top!.Content == caption);
        Assert.Equal(shown, story.Server.Hit!.Content == caption);
        Assert.Equal(shown, story.Personal(Ala)!.Hit!.Content == caption);
        Assert.Equal(shown, story.Personal(Ala)!.Memes!.Top!.Content == caption);
    }

    [Fact]
    public void Quote_ASpoiler_StaysHidden()
    {
        var data = Everything(People(new WrappedTestData()));
        var hit = data.Message(Ala, Memes, WrappedTestData.Local(2026, 9, 1), "zabójcą jest ||ogrodnik|| z parteru");
        foreach (var fan in new[] { Bob, Cyd, Dan, Ewa })
            data.React(hit, fan, "😂", addedAtUtc: hit.CreatedAtUtc.AddSeconds(30));

        var story = new WrappedStory(data.Build(), WrappedTestData.Year(2026), new ErrorLog());

        Assert.Equal("zabójcą jest ▇▇▇ z parteru", story.Server.Hit!.Content);
    }

    // Every week of the year: as many active weeks as weeks, never one more.
    [Fact]
    public void Streak_AMessageEveryDayOfAYear_HasNoMoreActiveWeeksThanWeeks()
    {
        var data = People(new WrappedTestData());
        data.Messages(Ala, General, WrappedTestData.Local(2025, 1, 1, 12), 365, TimeSpan.FromDays(1), i => $"dzień {i}");

        var streak = new WrappedStory(data.Build(), WrappedTestData.Year(2025), new ErrorLog()).Personal(Ala)!.Streak!;

        Assert.Equal(53, streak.ActiveWeeks);
        Assert.Equal(53, streak.Weeks);
    }

    // A past year is measured against the years before it, not against the ones that came later.
    [Fact]
    public void History_TheRecordOfAPastYear_NamesAnEarlierYear()
    {
        var data = People(new WrappedTestData());
        data.Messages(Ala, General, WrappedTestData.Local(2023, 3, 1), 20, TimeSpan.FromHours(5), i => $"a {i}");
        data.Messages(Ala, General, WrappedTestData.Local(2024, 3, 1), 60, TimeSpan.FromHours(5), i => $"b {i}");
        data.Messages(Ala, General, WrappedTestData.Local(2025, 3, 1), 40, TimeSpan.FromHours(5), i => $"c {i}");

        var history = new WrappedStory(data.Build(), WrappedTestData.Year(2024), new ErrorLog()).Personal(Ala)!.History!;

        Assert.Equal("record", history.Verdict);
        Assert.Equal(2023, history.VerdictYear);
    }

    // Two people who trade forty messages in one sitting had one conversation.
    [Fact]
    public void People_OneLongTalk_IsOneConversation()
    {
        var data = People(new WrappedTestData());
        var start = WrappedTestData.Local(2025, 3, 1, 20);
        for (var i = 0; i < 40; i++)
            data.Message(i % 2 == 0 ? Ala : Bob, General, start.AddMinutes(i), $"kwestia {i}");
        data.Messages(Cyd, General, WrappedTestData.Local(2025, 5, 1), 30, TimeSpan.FromHours(5), i => $"cyd {i}");

        var people = new WrappedStory(data.Build(), WrappedTestData.Year(2025), new ErrorLog()).Personal(Ala)!.People!;

        Assert.Equal(1, Assert.Single(people.Orbit, b => b.Member.Id == Bob).Chats);
    }

    // A personal story is the story of a period: a year the member sat out, or was not here
    // yet, has none, whatever the rest of the history holds. A game alone is enough of a year.
    [Fact]
    public void Story_APeriodWithNothingOfTheMember_HasNoPersonalStory()
    {
        var data = People(new WrappedTestData());
        data.Messages(Ala, General, WrappedTestData.Local(2024, 3, 1), 30, TimeSpan.FromHours(5), i => $"ala pisze {i}");
        data.Messages(Bob, General, WrappedTestData.Local(2025, 3, 1), 30, TimeSpan.FromHours(5), i => $"bob pisze {i}");
        data.Activity(Cyd, "Factorio", WrappedTestData.Local(2025, 4, 1, 20), 3);
        var built = data.Build();
        var errors = new ErrorLog();

        var lastYear = new WrappedStory(built, WrappedTestData.Year(2025), errors);
        Assert.Null(lastYear.Personal(Ala));
        Assert.NotNull(lastYear.Personal(Bob));
        Assert.NotNull(lastYear.Personal(Cyd));
        JsonSerializer.Serialize(lastYear.Personal(Cyd));

        var before = new WrappedStory(built, WrappedTestData.Year(2024), errors);
        Assert.NotNull(before.Personal(Ala));
        Assert.Null(before.Personal(Bob));
        Assert.Null(before.Personal(Cyd));

        var chronicle = new WrappedStory(built, WrappedTestData.AllTime, errors);
        Assert.All(new[] { Ala, Bob, Cyd }, id => Assert.NotNull(chronicle.Personal(id)));
        Assert.Null(chronicle.Personal(Dan));
        Assert.Empty(errors.Entries);
    }

    // Every personal story ends with a card. Who was around too little for a title gets a seat in
    // the audience, the same one every time, and it is no award: the gala and the list of members
    // know nothing about it.
    [Fact]
    public void Story_AMemberWithoutATitle_GetsATicket_ThatIsNoAward()
    {
        var data = People(new WrappedTestData());
        data.Messages(Ala, General, WrappedTestData.Local(2026, 3, 1), 40, TimeSpan.FromHours(5), i => $"ala pisze {i}");
        data.Messages(Bob, General, WrappedTestData.Local(2026, 3, 2), 3, TimeSpan.FromHours(5), i => $"bob pisze {i}");
        data.Channel(VoiceRoom, "glosowy", ChannelType.Voice)
            .Voice(Cyd, VoiceRoom, WrappedTestData.Local(2026, 3, 3, 20), WrappedTestData.Local(2026, 3, 3, 22));
        data.Activity(Dan, "Factorio", WrappedTestData.Local(2026, 4, 1, 20), 3);
        var built = data.Build();
        var errors = new ErrorLog();
        var story = new WrappedStory(built, WrappedTestData.Year(2026), errors);

        Assert.NotEqual("bilet", story.Personal(Ala)?.Award?.Key);
        Assert.NotEqual("common", story.Personal(Ala)?.Award?.Rarity);

        var ticket = story.Personal(Bob)?.Award;
        Assert.Equal(("bilet", "Bilet na Widownię", "common", Bob), (ticket?.Key, ticket?.Title, ticket?.Rarity, ticket?.Member.Id));
        Assert.Matches(@"^Rząd ([1-9]|1[0-2]), miejsce ([1-9]|1\d|2[0-4])\. 3\u00a0wiadomości, reszta to patrzenie\.$", ticket?.Reason);
        Assert.Equal(ticket, new WrappedStory(built, WrappedTestData.Year(2026), errors).Personal(Bob)?.Award);

        Assert.EndsWith("na głosowym i ani słowa na piśmie.", story.Personal(Cyd)?.Award?.Reason);
        Assert.EndsWith("Bez słowa, ale obecność odnotowana.", story.Personal(Dan)?.Award?.Reason);

        var server = story.Server;
        Assert.DoesNotContain(server.Awards, a => a.Key == "bilet");
        Assert.All(server.Members.Where(m => m.Member.Id != Ala), m => Assert.Null(m.AwardTitle));
        Assert.Empty(errors.Entries);
    }

    [Fact]
    public void Story_NoMessagesAtAll_StillBuildsAndSerializes()
    {
        var errors = new ErrorLog();
        var data = People(new WrappedTestData()).Build();

        foreach (var period in new[] { WrappedTestData.Year(2026), WrappedTestData.AllTime })
        {
            var story = new WrappedStory(data, period, errors);
            Assert.Equal(0, story.Server.Volume.Messages);
            Assert.Null(story.Personal(Ala));
            JsonSerializer.Serialize(story.Server);
        }

        Assert.Empty(errors.Entries);
    }

    // A little of everything over two years. No section may throw (the story would swallow it and
    // lose a slide), and no number may be NaN or infinite: the serializer refuses those.
    [Fact]
    public void Story_ASmallServerWithALittleOfEverything_BuildsEverySectionWithoutAnError()
    {
        ulong[] authors = [Ala, Bob, Cyd, Dan, Ewa];
        var errors = new ErrorLog();
        var built = Everything(People(new WrappedTestData())).Build();
        foreach (var period in new[] { WrappedTestData.Year(2025), WrappedTestData.Year(2026), WrappedTestData.AllTime })
        {
            var story = new WrappedStory(built, period, errors);
            JsonSerializer.Serialize(story.Server);
            Assert.Equal(authors.Length, story.Server.Members.Count);
            Assert.Equal(story.Server.Awards.Count, story.Server.Awards.Select(a => a.Title).Distinct().Count());

            foreach (var author in authors)
            {
                var personal = story.Personal(author);
                Assert.NotNull(personal);
                JsonSerializer.Serialize(personal);
            }
        }

        Assert.Empty(errors.Entries);
    }

    // Ala..Ewa over 2025 and 2026: messages in two channels with reactions, memes, mentions and
    // edits, forty evenings on voice with a game and music, and the small things of the quirks slide.
    // written: every message, for a test that wants to add to them.
    private static WrappedTestData Everything(WrappedTestData data, List<WrappedMessage>? written = null)
    {
        data.Channel(Memes, "memy").Channel(VoiceRoom, "Gramy", ChannelType.Voice);
        ulong[] authors = [Ala, Bob, Cyd, Dan, Ewa];
        string[] lines =
        [
            "siema, kto dzisiaj gra w valheim?", "xD dobre", "nie wiem, moze pozniej", "hahaha ale beka", "kurwa znowu rollback",
            "ja bym zjadł pizzę", "idę spać, dobranoc", "ale to jest dobre https://example.com/a", "serio?", "no i co teraz...",
        ];

        foreach (var year in new[] { 2025, 2026 })
        {
            var start = WrappedTestData.Local(year, 1, 3, 19);
            for (var i = 0; i < 400; i++)
            {
                var author = authors[(i * 7 + (i / 5)) % authors.Length];
                var at = start.AddHours(i * 19).AddMinutes(i % 50);
                var message = data.Message(author, i % 6 == 0 ? Memes : General, at, lines[i % lines.Length], attachments: i % 6 == 0);
                written?.Add(message);
                if (i % 3 == 0)
                    data.React(message, authors[(i + 1) % authors.Length], "😂", addedAtUtc: at.AddSeconds(40));
                if (i % 4 == 0)
                    data.React(message, authors[(i + 2) % authors.Length], "kekw", emoteId: 777, addedAtUtc: at.AddSeconds(90));
                if (i % 6 == 0)
                    data.Meme(message, $"hash{i % 9}", ["drake"], ["praca"], "Shrek");
                if (i % 10 == 0)
                    data.Mention(message, authors[(i + 3) % authors.Length]).Edit(message, at.AddMinutes(2));
            }
        }

        var evening = WrappedTestData.Local(2026, 3, 1, 20);
        for (var day = 0; day < 40; day++)
        {
            var at = evening.AddDays(day * 3);
            data.Voice(Ala, VoiceRoom, at, at.AddHours(3)).Voice(Bob, VoiceRoom, at.AddMinutes(10), at.AddHours(2), muted: day % 2 == 0);
            if (day % 2 == 0)
                data.Voice(Cyd, VoiceRoom, at.AddMinutes(30), at.AddHours(4), streaming: true);
            data.Activity(Ala, "Valheim", at, 3).Activity(Bob, "Valheim", at.AddMinutes(10), 2, activeHours: 1);
            data.Activity(Cyd, "Spotify", at, 2, type: PresenceTimeline.Listening);
        }

        return data.Device(Ala, 2026, 300, 40, 0, 320).Device(Bob, 2026, 10, 200, 5, 210)
            .BotUsage(Ala, evening, Guid.NewGuid(), 0, 0.02).BotUsage(Bob, evening.AddDays(1), Guid.NewGuid(), 0, 0.5)
            .NameChange(Dan, evening, "dan", "Dan the Man").PollVote(Ewa, evening)
            .Typing(Ala, General, evening).Downtime(evening.AddDays(2), evening.AddDays(2).AddHours(5));
    }

    // Everything, plus Zed, who is ahead of the five in all of it. username decides whether the
    // account still exists; the nickname the server gave it stays either way, as it does in the
    // bot's database.
    private static WrappedDataset WithALeader(string username)
    {
        List<WrappedMessage> written = [];
        var data = Everything(People(new WrappedTestData()).User(Zed, username, nickname: ZedNick), written);
        ulong[] crowd = [Ala, Bob, Cyd, Dan, Ewa];

        // The first message of the server.
        data.Message(Zed, General, WrappedTestData.Local(2025, 1, 1, 8), "pierwszy!");

        // The most messages of 2026, every one of them laughed at.
        foreach (var message in data.Messages(Zed, General, WrappedTestData.Local(2026, 1, 2, 13), 120, TimeSpan.FromDays(2), i => $"melduję się po raz {i}"))
            data.React(message, Ala, "😂", addedAtUtc: message.CreatedAtUtc.AddSeconds(20));

        // Thirty in a row on one evening: the flood of a day and the monologue.
        foreach (var message in data.Messages(Zed, General, WrappedTestData.Local(2026, 2, 10, 21), 30, TimeSpan.FromMinutes(1), i => $"i jeszcze jedno, punkt {i}"))
        {
            data.React(message, Ala, "😂", addedAtUtc: message.CreatedAtUtc.AddSeconds(20))
                .React(message, Bob, "😂", addedAtUtc: message.CreatedAtUtc.AddSeconds(30));
        }

        // The session of the year: an hour of four people, every second message Zed's.
        var session = WrappedTestData.Local(2026, 3, 15, 20);
        for (var i = 0; i < 60; i++)
            data.Message(i % 2 == 0 ? Zed : crowd[i / 2 % 3], General, session.AddMinutes(i), $"sesja, wiadomość {i}");

        // A rally with Ala, and four mornings on which Ala says a word and Zed shows up.
        var rally = WrappedTestData.Local(2026, 4, 20, 20);
        for (var i = 0; i < 20; i++)
            data.Message(i % 2 == 0 ? Zed : Ala, General, rally.AddMinutes(i), $"ping pong {i}");
        for (var day = 5; day <= 8; day++)
        {
            var morning = WrappedTestData.Local(2026, 5, day, 10);
            data.Message(Ala, General, morning, "jest tu ktoś?");
            data.Message(Zed, General, morning.AddMinutes(1), "jestem");
        }

        // A reaction under everything the others wrote, five seconds after it.
        foreach (var message in written.Where(m => m.Local.Year == 2026))
            data.React(message, Zed, "👍", addedAtUtc: message.CreatedAtUtc.AddSeconds(5));

        // The hit of the year and the meme of the year.
        var joke = data.Message(Zed, General, WrappedTestData.Local(2026, 5, 20, 18), "najlepszy dowcip tego roku, serio");
        foreach (var fan in crowd)
            data.React(joke, fan, "😂", addedAtUtc: joke.CreatedAtUtc.AddSeconds(15));
        for (var i = 0; i < 20; i++)
        {
            var meme = data.Message(Zed, Memes, WrappedTestData.Local(2026, 6, 1 + i, 12), i == 0 ? "patrzcie na to" : string.Empty, attachments: true);
            data.Meme(meme, $"own{i}");
            if (i == 0)
            {
                foreach (var fan in new[] { Ala, Bob, Cyd, Dan })
                    data.React(meme, fan, "😂", addedAtUtc: meme.CreatedAtUtc.AddSeconds(15));
            }
        }

        // First on voice and last to leave, in the game and with music on, every evening.
        var evening = WrappedTestData.Local(2026, 3, 1, 20);
        for (var day = 0; day < 40; day++)
        {
            var at = evening.AddDays(day * 3).AddMinutes(-30);
            data.Voice(Zed, VoiceRoom, at, at.AddHours(6))
                .Activity(Zed, "Valheim", at, 5)
                .Activity(Zed, "Spotify", at, 3, type: PresenceTimeline.Listening);
        }

        // The standing appointment of the week: Fridays at five, with Dan.
        var friday = WrappedTestData.Local(2026, 3, 6, 17);
        for (var week = 0; week < 30; week++)
            data.Voice(Zed, VoiceRoom, friday.AddDays(7 * week), friday.AddDays(7 * week).AddHours(1))
                .Voice(Dan, VoiceRoom, friday.AddDays(7 * week), friday.AddDays(7 * week).AddHours(1));

        // The most questions to the bot, and the name Ala calls the most. The first of those
        // calls is Ala's own hit, so a quote with a mention of Zed gets on a slide.
        for (var i = 0; i < 10; i++)
        {
            data.BotUsage(Zed, evening.AddDays(i), Guid.NewGuid(), 0, 0.1);
            var call = data.Message(Ala, General, WrappedTestData.Local(2026, 7, 1 + i, 9), $"<@{Zed}> chodź na valheim, runda {i}");
            data.Mention(call, Zed);
            if (i == 0)
            {
                foreach (var fan in new[] { Bob, Cyd, Dan, Ewa })
                    data.React(call, fan, "🔥", addedAtUtc: call.CreatedAtUtc.AddSeconds(50));
            }
        }

        return data.Build();
    }

    private static WrappedTestData People(WrappedTestData data) => data
        .User(Ala, "ala").User(Bob, "bob").User(Cyd, "cyd").User(Dan, "dan").User(Ewa, "ewa")
        .Channel(General, "general");

    // What the story logs when a section throws: a test wants to see it, not lose a slide.
    private sealed class ErrorLog : ILogger
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
                Entries.Add($"{formatter(state, exception)} {exception}");
        }
    }
}
