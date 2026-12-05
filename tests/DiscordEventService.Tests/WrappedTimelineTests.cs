using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services.Wrapped;
using Xunit;

namespace DiscordEventService.Tests;

// The pure building blocks under the Wrapped dataset: downtime windows, the voice and presence
// timelines, the reaction log replay and the period arithmetic. No database, fixed dates.
public sealed class WrappedTimelineTests
{
    private const ulong Ala = 1;
    private const ulong Bob = 2;
    private const ulong Lobby = 7;
    private const ulong Arena = 8;
    private const string Factorio = """[{"name":"Factorio","type":0,"streamUrl":null}]""";

    private static readonly DateTime Day = new(2025, 3, 10, 0, 0, 0, DateTimeKind.Utc);

    // 10:00-11:10 (three ranges that overlap or touch) and 13:00-13:05.
    private static readonly DowntimeWindows Windows = new(
    [
        Range(13, 0, 13, 5),
        Range(10, 20, 11, 0),
        Range(10, 0, 10, 30),
        Range(11, 0, 11, 10),
        Range(10, 5, 10, 10),
        Range(12, 0, 12, 0),
        Range(12, 30, 12, 20),
    ]);

    private static DateTime At(int hour, int minute = 0, int second = 0) => Day.AddHours(hour).AddMinutes(minute).AddSeconds(second);

    private static TimeRange Range(int fromHour, int fromMinute, int toHour, int toMinute) =>
        new(At(fromHour, fromMinute), At(toHour, toMinute));

    // ---- DowntimeWindows ----

    [Fact]
    public void Downtime_OverlappingTouchingAndEmptyRanges_BecomeDisjointSortedWindows()
    {
        Assert.Equal([Range(10, 0, 11, 10), Range(13, 0, 13, 5)], Windows.EndingAfter(DateTime.MinValue));
        Assert.Empty(DowntimeWindows.None.EndingAfter(DateTime.MinValue));
    }

    [Fact]
    public void Downtime_EndingAfter_SkipsWindowsThatAreOverByThen()
    {
        Assert.Equal([Range(10, 0, 11, 10), Range(13, 0, 13, 5)], Windows.EndingAfter(At(11, 9)));
        // A window that ends exactly at the instant is over.
        Assert.Equal([Range(13, 0, 13, 5)], Windows.EndingAfter(At(11, 10)));
        Assert.Empty(Windows.EndingAfter(At(13, 5)));
    }

    [Fact]
    public void Downtime_Uptime_ReturnsThePartsOfASegmentOutsideEveryWindow()
    {
        Assert.Equal(
            [Range(9, 0, 10, 0), Range(11, 10, 13, 0), Range(13, 5, 14, 0)],
            Windows.Uptime(Range(9, 0, 14, 0)));

        Assert.Empty(Windows.Uptime(Range(10, 10, 10, 50)));
        Assert.Equal([Range(11, 10, 12, 0)], Windows.Uptime(Range(10, 30, 12, 0)));
        Assert.Equal([Range(14, 0, 15, 0)], Windows.Uptime(Range(14, 0, 15, 0)));
        Assert.Equal([Range(11, 10, 13, 0)], Windows.Uptime(Range(11, 10, 13, 0)));
    }

    [Fact]
    public void Downtime_UptimeFirstPieceOnly_KeepsThePartBeforeTheFirstWindow_AndNothingWithoutOne()
    {
        Assert.Equal([Range(9, 0, 10, 0)], Windows.Uptime(Range(9, 0, 14, 0), firstPieceOnly: true));

        // No window touches the segment: nothing says when it really ended.
        Assert.Empty(Windows.Uptime(Range(14, 0, 15, 0), firstPieceOnly: true));
        Assert.Empty(DowntimeWindows.None.Uptime(Range(9, 0, 14, 0), firstPieceOnly: true));

        // It starts inside a window: there is no part before it.
        Assert.Empty(Windows.Uptime(Range(10, 30, 12, 0), firstPieceOnly: true));
    }

    [Fact]
    public void Downtime_CutAtFirst_StopsASegmentAtTheFirstWindowThatTouchesIt()
    {
        Assert.Equal(At(10), Windows.CutAtFirst(At(9), At(14)));
        Assert.Equal(At(10, 30), Windows.CutAtFirst(At(10, 30), At(12)));
        Assert.Equal(At(12), Windows.CutAtFirst(At(11, 20), At(12)));
        Assert.Equal(At(13), Windows.CutAtFirst(At(11, 20), At(13)));
        Assert.Equal(At(14), DowntimeWindows.None.CutAtFirst(At(9), At(14)));
    }

    // ---- VoiceTimeline ----

    [Fact]
    public void Voice_JoinMoveLeave_IsOneIntervalPerChannelInTheStateOfItsEvent()
    {
        VoiceEvent[] events =
        [
            // Out of order on purpose: the timeline sorts each user's events.
            new(Ala, At(22), Arena, null, false, false, false, false),
            new(Ala, At(20), null, Lobby, false, false, false, false),
            new(Bob, At(20, 15), null, Lobby, true, true, false, true),
            new(Ala, At(21), Lobby, Arena, true, false, true, false),
            new(Bob, At(20, 45), Lobby, null, false, false, false, false),
        ];

        var intervals = VoiceTimeline.Build(events, DowntimeWindows.None);

        Assert.Equal(
            [
                new VoiceInterval(Ala, Lobby, At(20), At(21), false, false, false, false),
                new VoiceInterval(Ala, Arena, At(21), At(22), true, false, true, false),
                new VoiceInterval(Bob, Lobby, At(20, 15), At(20, 45), true, true, false, true),
            ],
            intervals.OrderBy(i => i.UserId).ThenBy(i => i.StartUtc));
        Assert.Equal(3600, intervals[0].Seconds);
    }

    [Fact]
    public void Voice_MissedLeave_CountsOnlyUpToTheFirstDowntime_AndNotAtAllWithoutOne()
    {
        // The next event starts from "not in voice": the leave in between was never seen.
        VoiceEvent[] events =
        [
            new(Ala, At(20), null, Lobby, false, false, false, false),
            new(Ala, At(20).AddDays(1), null, Lobby, false, false, false, false),
            new(Ala, At(21).AddDays(1), Lobby, null, false, false, false, false),
        ];

        Assert.Equal(
            [new VoiceInterval(Ala, Lobby, At(20).AddDays(1), At(21).AddDays(1), false, false, false, false)],
            VoiceTimeline.Build(events, DowntimeWindows.None));

        var withDeploy = VoiceTimeline.Build(events, new DowntimeWindows([Range(20, 30, 20, 40)]));
        Assert.Equal(
            [
                new VoiceInterval(Ala, Lobby, At(20), At(20, 30), false, false, false, false),
                new VoiceInterval(Ala, Lobby, At(20).AddDays(1), At(21).AddDays(1), false, false, false, false),
            ],
            withDeploy);
    }

    [Fact]
    public void Voice_MoveSeenFromAnotherChannel_IsAMissedLeaveToo()
    {
        VoiceEvent[] events =
        [
            new(Ala, At(20), null, Lobby, false, false, false, false),
            new(Ala, At(23), Arena, null, false, false, false, false),
        ];

        Assert.Empty(VoiceTimeline.Build(events, DowntimeWindows.None));
    }

    [Fact]
    public void Voice_DowntimeInsideASeenSegment_CutsItInTwo()
    {
        VoiceEvent[] events =
        [
            new(Ala, At(20), null, Lobby, false, false, false, false),
            new(Ala, At(22), Lobby, null, false, false, false, false),
        ];

        var intervals = VoiceTimeline.Build(events, new DowntimeWindows([Range(20, 30, 20, 40)]));

        Assert.Equal(
            [
                new VoiceInterval(Ala, Lobby, At(20), At(20, 30), false, false, false, false),
                new VoiceInterval(Ala, Lobby, At(20, 40), At(22), false, false, false, false),
            ],
            intervals);
    }

    [Fact]
    public void Voice_LastEventOfSomebodyStillInAChannel_OpensNoInterval()
    {
        Assert.Empty(VoiceTimeline.Build([new VoiceEvent(Ala, At(20), null, Lobby, false, false, false, false)], DowntimeWindows.None));

        // A mute toggle closes the first segment; the muted one after it has no end yet.
        VoiceEvent[] events =
        [
            new(Ala, At(20), null, Lobby, false, false, false, false),
            new(Ala, At(20, 30), Lobby, Lobby, true, false, false, false),
        ];
        Assert.Equal(
            [new VoiceInterval(Ala, Lobby, At(20), At(20, 30), false, false, false, false)],
            VoiceTimeline.Build(events, DowntimeWindows.None));
    }

    [Fact]
    public void Voice_Sittings_JoinBreaksUpToTheLimit()
    {
        VoiceInterval[] intervals =
        [
            new(Ala, Arena, At(22, 10), At(23), false, false, false, false),
            new(Ala, Lobby, At(20), At(21), false, false, false, false),
            new(Ala, Arena, At(21, 3), At(22), true, false, false, false),
            new(Ala, Arena, At(21, 30), At(21, 40), false, false, false, false),
        ];

        var sittings = VoiceTimeline.Sittings(intervals, TimeSpan.FromMinutes(5));

        // A 3 minute break is the same sitting, a 10 minute one is not...
        Assert.Equal([Range(20, 0, 22, 0), Range(22, 10, 23, 0)], sittings);

        // ...unless ten minutes is the limit: a break of exactly the limit still joins.
        Assert.Equal(
            [Range(20, 0, 23, 0)],
            VoiceTimeline.Sittings(intervals, TimeSpan.FromMinutes(10)));
    }

    // ---- PresenceTimeline ----

    private static PresenceRow Row(ulong userId, DateTime atUtc, string? activities = Factorio, int desktop = 1, int mobile = 0, int web = 0) =>
        new(userId, atUtc, desktop, mobile, web, activities);

    [Fact]
    public void Presence_OneGameAcrossUpdates_IsOneSession()
    {
        var facts = PresenceTimeline.Build(
            [Row(Ala, At(10)), Row(Ala, At(10, 30)), Row(Ala, At(11), activities: null)],
            DowntimeWindows.None);

        var session = Assert.Single(facts.Activities);
        Assert.Equal(new ActivitySession(Ala, "Factorio", PresenceTimeline.Playing, At(10), At(11), 3600, 3600), session);
    }

    [Fact]
    public void Presence_BreakOverFiveMinutes_SplitsTheSession()
    {
        var facts = PresenceTimeline.Build(
            [Row(Ala, At(10)), Row(Ala, At(10, 30), activities: null), Row(Ala, At(10, 40)), Row(Ala, At(11), activities: null)],
            DowntimeWindows.None);

        Assert.Equal(
            [
                new ActivitySession(Ala, "Factorio", PresenceTimeline.Playing, At(10), At(10, 30), 1800, 1800),
                new ActivitySession(Ala, "Factorio", PresenceTimeline.Playing, At(10, 40), At(11), 1200, 1200),
            ],
            facts.Activities);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void Presence_BreakUpToFiveMinutes_StaysOneSession_WithoutCountingTheBreak(int breakMinutes)
    {
        var facts = PresenceTimeline.Build(
            [Row(Ala, At(10)), Row(Ala, At(10, 30), activities: null), Row(Ala, At(10, 30 + breakMinutes)), Row(Ala, At(11), activities: null)],
            DowntimeWindows.None);

        var session = Assert.Single(facts.Activities);
        Assert.Equal(At(10), session.StartUtc);
        Assert.Equal(At(11), session.EndUtc);
        Assert.Equal(3600 - (breakMinutes * 60), session.Seconds);
    }

    [Fact]
    public void Presence_SegmentRunningIntoDowntime_EndsWhereTheDowntimeStarts()
    {
        var downtime = new DowntimeWindows([Range(10, 20, 10, 50)]);

        var cut = PresenceTimeline.Build([Row(Ala, At(10)), Row(Ala, At(12), activities: null)], downtime);
        Assert.Equal(
            new ActivitySession(Ala, "Factorio", PresenceTimeline.Playing, At(10), At(10, 20), 1200, 1200),
            Assert.Single(cut.Activities));

        // The boot snapshot after the outage opens the next segment; half an hour apart is a new session.
        var resumed = PresenceTimeline.Build(
            [Row(Ala, At(10)), Row(Ala, At(10, 50)), Row(Ala, At(11, 30), activities: null)], downtime);
        Assert.Equal(
            [
                new ActivitySession(Ala, "Factorio", PresenceTimeline.Playing, At(10), At(10, 20), 1200, 1200),
                new ActivitySession(Ala, "Factorio", PresenceTimeline.Playing, At(10, 50), At(11, 30), 2400, 2400),
            ],
            resumed.Activities);
    }

    // Statuses as presence_events stores them: 0 offline, 1 online, 2 idle, 4 do not disturb.
    [Theory]
    [InlineData(1, 0, 0, true)]
    [InlineData(4, 0, 0, true)]
    [InlineData(2, 0, 0, false)]
    [InlineData(2, 1, 1, false)]
    [InlineData(0, 1, 0, true)]
    [InlineData(0, 0, 4, true)]
    [InlineData(0, 2, 2, false)]
    [InlineData(0, 0, 0, false)]
    public void Presence_AtKeyboard_IsTheDesktopClientAwake_OrAnotherOneWhenThereIsNoDesktop(int desktop, int mobile, int web, bool active)
    {
        var facts = PresenceTimeline.Build(
            [Row(Ala, At(10), desktop: desktop, mobile: mobile, web: web), Row(Ala, At(11), activities: null)],
            DowntimeWindows.None);

        var session = Assert.Single(facts.Activities);
        Assert.Equal(3600, session.Seconds);
        Assert.Equal(active ? 3600 : 0, session.ActiveSeconds);
    }

    [Fact]
    public void Presence_DeviceSeconds_CountEveryClientThatIsOn_AndSkipSegmentsOverTwelveHours()
    {
        PresenceRow[] rows =
        [
            // An hour with the desktop online and the phone idle: both are on.
            Row(Ala, At(10), activities: null, desktop: 1, mobile: 2),
            Row(Ala, At(11), activities: null, desktop: 0, mobile: 1),
            Row(Ala, At(11, 30), activities: null, desktop: 0),
            // 13 hours "online": the client is long gone, the segment says nothing.
            Row(Ala, At(12), activities: null),
            // Exactly 12 hours still counts.
            Row(Ala, At(25), activities: null),
            Row(Ala, At(37), activities: null),
            // 23:30 UTC on New Year's Eve is already next year in Warsaw.
            Row(Bob, new DateTime(2025, 12, 31, 23, 30, 0, DateTimeKind.Utc), activities: null, desktop: 0, web: 1),
            Row(Bob, new DateTime(2026, 1, 1, 0, 30, 0, DateTimeKind.Utc), activities: null),
        ];

        var facts = PresenceTimeline.Build(rows, DowntimeWindows.None);

        Assert.Equal(
            [
                new WrappedDeviceTime(Ala, 2025, 3600 + 43200, 3600 + 1800, 0, 3600 + 1800 + 43200),
                new WrappedDeviceTime(Bob, 2026, 0, 0, 3600, 3600),
            ],
            facts.DeviceTime.OrderBy(d => d.UserId));
        Assert.Empty(facts.Activities);
    }

    [Fact]
    public void Presence_LongIdleGame_IsStillASession_ThoughItSaysNothingAboutTheDevice()
    {
        var facts = PresenceTimeline.Build([Row(Ala, At(10), desktop: 2), Row(Ala, At(30), activities: null)], DowntimeWindows.None);

        var session = Assert.Single(facts.Activities);
        Assert.Equal(20 * 3600, session.Seconds);
        Assert.Equal(0, session.ActiveSeconds);
        Assert.Empty(facts.DeviceTime);
    }

    [Fact]
    public void Presence_SessionsOfTwoUsers_DoNotLeakIntoEachOther()
    {
        const string spotify = """[{"name":"Spotify","type":2,"streamUrl":null},{"name":"Factorio","type":0,"streamUrl":null}]""";
        PresenceRow[] rows =
        [
            Row(Ala, At(10), spotify),
            Row(Ala, At(10, 3), spotify),
            Row(Ala, At(10, 6)),
            Row(Ala, At(11), activities: null),
            Row(Bob, At(10, 30)),
            Row(Bob, At(11)),
        ];

        var facts = PresenceTimeline.Build(rows, DowntimeWindows.None);

        Assert.Equal(
            [
                new ActivitySession(Ala, "Factorio", PresenceTimeline.Playing, At(10), At(11), 3600, 3600),
                new ActivitySession(Ala, "Spotify", PresenceTimeline.Listening, At(10), At(10, 6), 360, 360),
                new ActivitySession(Bob, "Factorio", PresenceTimeline.Playing, At(10, 30), At(11), 1800, 1800),
            ],
            facts.Activities.OrderBy(a => a.UserId).ThenBy(a => a.Name, StringComparer.Ordinal));
    }

    [Fact]
    public void Presence_ParseActivities_KeepsGamesStreamsAndListening_AndSurvivesJunk()
    {
        const string mixed =
            """
            [{"name":"Factorio","type":0},{"name":"Custom Status","type":4},{"name":"Factorio","type":0},
             {"name":"","type":0},{"type":2},{"name":"Spotify","type":2,"streamUrl":null},{"name":"Live","type":1},
             {"name":42,"type":0},{"name":"Chess","type":"0"}, 5, "text", null]
            """;

        Assert.Equal(
            [("Factorio", 0), ("Live", 1), ("Spotify", 2)],
            PresenceTimeline.ParseActivities(mixed).OrderBy(a => a.Type));

        Assert.Empty(PresenceTimeline.ParseActivities("not json at all"));
        Assert.Empty(PresenceTimeline.ParseActivities("""{"name":"Factorio","type":0}"""));
        Assert.Empty(PresenceTimeline.ParseActivities("[]"));
        Assert.Empty(PresenceTimeline.ParseActivities("null"));
        Assert.Empty(PresenceTimeline.ParseActivities(string.Empty));
    }

    // ---- WrappedReactionFolder ----

    private static ReactionRow Reaction(
        ulong messageId, ulong userId, ReactionEventType type, DateTime atUtc, string emote = "👍", ulong? emoteId = 0) =>
        new(messageId, userId, emoteId, emote, false, type, atUtc);

    [Fact]
    public void Reactions_AddedThenItsBackfilledTwins_AreOneReactionWithTheLiveTime()
    {
        var folded = WrappedReactionFolder.Fold(
        [
            Reaction(1, Ala, ReactionEventType.Added, At(10)),
            Reaction(1, Ala, ReactionEventType.Backfilled, At(15)),
            Reaction(1, Ala, ReactionEventType.Backfilled, At(16)),
        ]);

        var reaction = Assert.Single(folded);
        Assert.Equal((1UL, Ala, "👍", At(10)), (reaction.MessageId, reaction.UserId, reaction.Emote.Key, reaction.AddedAtUtc!.Value));
    }

    [Fact]
    public void Reactions_KnownFromABackfillOnly_IsThereWithoutATime()
    {
        var reaction = Assert.Single(WrappedReactionFolder.Fold([Reaction(1, Ala, ReactionEventType.Backfilled, At(15), "🔥")]));

        Assert.Equal("🔥", reaction.Emote.Name);
        Assert.Null(reaction.AddedAtUtc);
    }

    [Fact]
    public void Reactions_Removed_IsGone_AndPutBackComesWithTheNewTime()
    {
        var folded = WrappedReactionFolder.Fold(
        [
            Reaction(1, Ala, ReactionEventType.Added, At(10)),
            Reaction(1, Ala, ReactionEventType.Removed, At(11)),
            Reaction(2, Bob, ReactionEventType.Added, At(10)),
            Reaction(2, Bob, ReactionEventType.Removed, At(11)),
            Reaction(2, Bob, ReactionEventType.Added, At(12)),
            // Removed before the bot ever saw it added.
            Reaction(3, Bob, ReactionEventType.Removed, At(12)),
        ]);

        var reaction = Assert.Single(folded);
        Assert.Equal((2UL, Bob, At(12)), (reaction.MessageId, reaction.UserId, reaction.AddedAtUtc!.Value));
    }

    [Fact]
    public void Reactions_Cleared_TakesEverythingOffTheMessage_AndEmojiClearedOnlyThatEmote()
    {
        var folded = WrappedReactionFolder.Fold(
        [
            Reaction(1, Ala, ReactionEventType.Added, At(10)),
            Reaction(1, Bob, ReactionEventType.Added, At(10), "🔥"),
            Reaction(2, Ala, ReactionEventType.Added, At(10)),
            Reaction(1, 0, ReactionEventType.Cleared, At(11), string.Empty, null),
            // After the clear the same person reacts again.
            Reaction(1, Bob, ReactionEventType.Added, At(12), "🔥"),

            Reaction(3, Ala, ReactionEventType.Added, At(10)),
            Reaction(3, Bob, ReactionEventType.Added, At(10)),
            Reaction(3, Bob, ReactionEventType.Added, At(10), "🔥"),
            Reaction(3, 0, ReactionEventType.EmojiCleared, At(11)),
        ]);

        Assert.Equal(
            [(1UL, Bob, "🔥"), (2UL, Ala, "👍"), (3UL, Bob, "🔥")],
            folded.Select(r => (r.MessageId, r.UserId, r.Emote.Key)).OrderBy(r => r.MessageId));
        Assert.Equal(At(12), folded.Single(r => r.MessageId == 1).AddedAtUtc);
    }

    [Fact]
    public void Reactions_EmoteIdZero_IsAUnicodeEmoji_AndACustomEmoteIsKeyedByItsId()
    {
        var unicode = WrappedEmote.From("👍", 0, false);
        Assert.Null(unicode.Id);
        Assert.Equal("👍", unicode.Key);
        Assert.Equal(unicode, WrappedEmote.From("👍", null, false));

        var custom = WrappedEmote.From("kekw", 55, true);
        Assert.Equal(55UL, custom.Id);
        Assert.Equal("55", custom.Key);

        Assert.True(WrappedEmote.From("😂", 0, false).IsLaugh);
        Assert.False(unicode.IsLaugh);
        Assert.True(custom.IsLaugh);
        Assert.False(WrappedEmote.From("pepe", 56, false).IsLaugh);

        var folded = WrappedReactionFolder.Fold(
        [
            // The live row stores 0, a backfill row null: the same thumbs up.
            Reaction(1, Ala, ReactionEventType.Added, At(10), "👍", 0),
            Reaction(1, Ala, ReactionEventType.Backfilled, At(15), "👍", null),
            // A renamed custom emote keeps its id, so it is still one reaction.
            Reaction(1, Ala, ReactionEventType.Added, At(10), "kek", 55),
            Reaction(1, Ala, ReactionEventType.Backfilled, At(15), "kekw", 55),
            // Two custom emotes with one name are two reactions.
            Reaction(1, Ala, ReactionEventType.Added, At(10), "kek", 77),
        ]);

        Assert.Equal(["55", "77", "👍"], folded.Select(r => r.Emote.Key).Order(StringComparer.Ordinal));
        Assert.Null(folded.Single(r => r.Emote.Key == "👍").Emote.Id);
    }

    // ---- WrappedPeriod ----

    [Fact]
    public void Period_FinishedYear_RunsFromWarsawMidnightToWarsawMidnight()
    {
        var period = WrappedPeriod.ForYear(2025, WrappedTestData.Now);

        Assert.Equal("2025", period.Key);
        Assert.Equal(2025, period.Year);
        // Warsaw is UTC+1 in winter.
        Assert.Equal(new DateTime(2024, 12, 31, 23, 0, 0, DateTimeKind.Utc), period.FromUtc);
        Assert.Equal(new DateTime(2025, 12, 31, 23, 0, 0, DateTimeKind.Utc), period.ToUtc);
        Assert.True(period.IsComplete);
        Assert.False(period.IsAllTime);

        Assert.True(period.Contains(period.FromUtc));
        Assert.False(period.Contains(period.FromUtc.AddTicks(-1)));
        Assert.True(period.Contains(period.ToUtc.AddTicks(-1)));
        Assert.False(period.Contains(period.ToUtc));
    }

    [Fact]
    public void Period_YearStillRunning_StopsAtNowAndIsNotComplete()
    {
        var period = WrappedPeriod.ForYear(2026, WrappedTestData.Now);

        Assert.Equal(new DateTime(2025, 12, 31, 23, 0, 0, DateTimeKind.Utc), period.FromUtc);
        Assert.Equal(WrappedTestData.Now, period.ToUtc);
        Assert.False(period.IsComplete);

        // The year is over at Warsaw midnight, an hour before the UTC one.
        var midnight = new DateTime(2026, 12, 31, 23, 0, 0, DateTimeKind.Utc);
        Assert.False(WrappedPeriod.ForYear(2026, midnight.AddSeconds(-1)).IsComplete);
        Assert.True(WrappedPeriod.ForYear(2026, midnight).IsComplete);
        Assert.Equal(midnight, WrappedPeriod.ForYear(2026, midnight.AddHours(5)).ToUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("20x5")]
    [InlineData(" 2025")]
    [InlineData("+2025")]
    [InlineData("-2025")]
    [InlineData("2025.0")]
    [InlineData("0x7E9")]
    [InlineData("99999999999999999999")]
    [InlineData("2019")]
    [InlineData("2027")]
    [InlineData("1999")]
    [InlineData("alle")]
    public void Period_Parse_RejectsJunkAndYearsOutsideTheData(string? key) =>
        Assert.Null(WrappedPeriod.Parse(key, firstYear: 2020, WrappedTestData.Now));

    [Fact]
    public void Period_Parse_TakesTheYearsWithDataAndAll()
    {
        Assert.Equal(WrappedPeriod.ForYear(2020, WrappedTestData.Now), WrappedPeriod.Parse("2020", 2020, WrappedTestData.Now));
        Assert.Equal(WrappedPeriod.ForYear(2026, WrappedTestData.Now), WrappedPeriod.Parse("2026", 2020, WrappedTestData.Now));

        // "This year" is the local one: half an hour past Warsaw midnight it is already 2027.
        var newYear = new DateTime(2026, 12, 31, 23, 30, 0, DateTimeKind.Utc);
        Assert.Equal(2027, WrappedPeriod.Parse("2027", 2020, newYear)!.Year);

        foreach (var key in new[] { "all", "ALL", "All" })
        {
            var all = WrappedPeriod.Parse(key, 2020, WrappedTestData.Now)!;
            Assert.Equal("all", all.Key);
            Assert.Null(all.Year);
            Assert.True(all.IsAllTime);
            Assert.False(all.IsComplete);
            Assert.Equal(WrappedTestData.Now, all.ToUtc);
            Assert.True(all.Contains(new DateTime(2016, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
            Assert.False(all.Contains(WrappedTestData.Now));
        }
    }

    [Fact]
    public void Period_PreviousAndLocalTime_FollowTheWarsawCalendar()
    {
        Assert.Equal(WrappedPeriod.ForYear(2025, WrappedTestData.Now), WrappedPeriod.ForYear(2026, WrappedTestData.Now).Previous(WrappedTestData.Now));
        Assert.Null(WrappedPeriod.AllTime(WrappedTestData.Now).Previous(WrappedTestData.Now));

        // UTC+1 in winter, UTC+2 in summer.
        Assert.Equal(new DateTime(2026, 1, 15, 13, 0, 0), WrappedPeriod.ToLocal(new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 7, 15, 14, 0, 0), WrappedPeriod.ToLocal(new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Unspecified)));
        Assert.Equal(new DateTime(2025, 7, 15, 10, 0, 0, DateTimeKind.Utc), WrappedTestData.Local(2025, 7, 15, 12));
    }
}
