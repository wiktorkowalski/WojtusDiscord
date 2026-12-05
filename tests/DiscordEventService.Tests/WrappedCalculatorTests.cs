using System.Text.Json;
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
        var data = People(new WrappedTestData());
        ulong[] authors = [Ala, Bob, Cyd, Dan];

        // A thousand ordinary messages last year, two hundred this year: the same filler in both.
        var last = WrappedTestData.Local(2025, 2, 1);
        for (var i = 0; i < 1000; i++)
            data.Message(authors[i % 4], General, last.AddHours(i * 6), $"lorem{i % 40} ipsum{i % 35} dolor{i % 30}");
        var now = WrappedTestData.Local(2026, 2, 1);
        for (var i = 0; i < 200; i++)
            data.Message(authors[i % 4], General, now.AddHours(i * 6), $"lorem{i % 40} ipsum{i % 35} dolor{i % 30}");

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
        Assert.DoesNotContain(story.Server.Members, m => m.Member.Id == Ghost);
        Assert.DoesNotContain(story.Server.Awards, a => a.Member.Id == Ghost);
        Assert.Null(story.Personal(Ghost));
        Assert.NotNull(story.Personal(Ala));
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
        var data = People(new WrappedTestData())
            .Channel(101, "memy")
            .Channel(200, "Gramy", Data.Entities.Core.ChannelType.Voice);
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
                var message = data.Message(author, i % 6 == 0 ? 101UL : General, at, lines[i % lines.Length], attachments: i % 6 == 0);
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
            data.Voice(Ala, 200, at, at.AddHours(3)).Voice(Bob, 200, at.AddMinutes(10), at.AddHours(2), muted: day % 2 == 0);
            if (day % 2 == 0)
                data.Voice(Cyd, 200, at.AddMinutes(30), at.AddHours(4), streaming: true);
            data.Activity(Ala, "Valheim", at, 3).Activity(Bob, "Valheim", at.AddMinutes(10), 2, activeHours: 1);
            data.Activity(Cyd, "Spotify", at, 2, type: PresenceTimeline.Listening);
        }

        data.Device(Ala, 2026, 300, 40, 0, 320).Device(Bob, 2026, 10, 200, 5, 210)
            .BotUsage(Ala, evening, Guid.NewGuid(), 0, 0.02).BotUsage(Bob, evening.AddDays(1), Guid.NewGuid(), 0, 0.5)
            .NameChange(Dan, evening, "dan", "Dan the Man").PollVote(Ewa, evening)
            .Typing(Ala, General, evening).Downtime(evening.AddDays(2), evening.AddDays(2).AddHours(5));

        var errors = new ErrorLog();
        var built = data.Build();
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
