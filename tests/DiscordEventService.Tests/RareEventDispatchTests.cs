using DiscordEventService.Data.Entities.Events;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static DiscordEventService.Tests.GatewayHarness;

namespace DiscordEventService.Tests;

// Events the guild has seldom or never sent: nobody would notice a handler that drops them.
public sealed class RareEventDispatchTests : IAsyncLifetime
{
    // A database for each test: the asserts count whole tables, and a handler can still write after its test.
    private readonly PostgresFixture _database = new();
    private GatewayHarness _gateway = null!;

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        _gateway = await StartAsync(_database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        await _gateway.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task StageInstance_CreateUpdateDelete()
    {
        await _gateway.SendAsync("STAGE_INSTANCE_CREATE", Stage("wykład"));
        var created = await _gateway.StoredAsync(db => db.StageInstanceEvents.Where(s => s.EventType == StageInstanceEventType.Created));
        Assert.Equal((61UL, GuildId, StageChannelId, "wykład", 2),
            (created.StageInstanceDiscordId, created.GuildDiscordId, created.ChannelDiscordId, created.TopicAfter, created.PrivacyLevelAfter));

        await _gateway.SendAsync("STAGE_INSTANCE_UPDATE", Stage("koncert"));
        var updated = await _gateway.StoredAsync(db => db.StageInstanceEvents.Where(s => s.EventType == StageInstanceEventType.Updated));
        Assert.Equal(("wykład", "koncert"), (updated.TopicBefore, updated.TopicAfter));

        await _gateway.SendAsync("STAGE_INSTANCE_DELETE", Stage("koncert"));
        await _gateway.StoredAsync(db => db.StageInstanceEvents.Where(s => s.EventType == StageInstanceEventType.Deleted));
        var row = await _gateway.StoredAsync(db => db.StageInstances.Where(s => s.IsDeleted));
        Assert.Equal("koncert", row.Topic);
        await _gateway.StoredAsync(db => db.StageInstances.Where(s => s.Channel.DiscordId == StageChannelId));
    }

    [Fact]
    public async Task StageInstance_AnUpdateOfAnUnseenStageStoresIt()
    {
        await _gateway.SendAsync("STAGE_INSTANCE_UPDATE", Stage("koncert"));

        await _gateway.StoredAsync(db => db.StageInstances.Where(s => s.DiscordId == 61 && s.Topic == "koncert"));
    }

    [Fact]
    public async Task ScheduledEvent_CreateUpdateCompleteDelete()
    {
        await _gateway.SendAsync("GUILD_SCHEDULED_EVENT_CREATE", Scheduled(status: 1));
        var created = await _gateway.StoredAsync(db => db.ScheduledEvents.Where(s => s.EventType == ScheduledEventEventType.Created));
        Assert.Equal((71UL, VoiceChannelId, OwnerId, "granie", "opis", 1, 2),
            (created.EventDiscordId, created.ChannelDiscordId, created.CreatorDiscordId, created.Name, created.Description, created.Status, created.EntityType));
        Assert.Equal(new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc), created.ScheduledStartTimeUtc);
        await _gateway.StoredAsync(db => db.GuildScheduledEvents.Where(s =>
            s.DiscordId == 71 && s.Channel!.DiscordId == VoiceChannelId && s.Creator!.DiscordId == OwnerId));

        await _gateway.SendAsync("GUILD_SCHEDULED_EVENT_UPDATE", Scheduled(status: 2));
        await _gateway.StoredAsync(db => db.ScheduledEvents.Where(s => s.EventType == ScheduledEventEventType.Updated && s.Status == 2));

        await _gateway.SendAsync("GUILD_SCHEDULED_EVENT_UPDATE", Scheduled(status: 3));
        await _gateway.StoredAsync(db => db.ScheduledEvents.Where(s =>
            s.EventType == ScheduledEventEventType.Completed && s.Status == 3 && s.CreatorDiscordId == OwnerId && s.Description == "opis"));

        await _gateway.SendAsync("GUILD_SCHEDULED_EVENT_DELETE", Scheduled(status: 3));
        await _gateway.StoredAsync(db => db.ScheduledEvents.Where(s => s.EventType == ScheduledEventEventType.Deleted && s.CreatorDiscordId == OwnerId));
        await _gateway.StoredAsync(db => db.GuildScheduledEvents.Where(s => s.IsDeleted));
    }

    [Fact]
    public async Task ScheduledEvent_CountsTheUsers()
    {
        const string user = """{"guild_id":"1","user_id":"12","guild_scheduled_event_id":"71"}""";
        await _gateway.SendAsync("GUILD_SCHEDULED_EVENT_CREATE", Scheduled(status: 1));
        await _gateway.StoredAsync(db => db.GuildScheduledEvents);

        await _gateway.SendAsync("GUILD_SCHEDULED_EVENT_USER_ADD", user);
        await _gateway.StoredAsync(db => db.ScheduledEvents.Where(s => s.EventType == ScheduledEventEventType.UserAdded && s.UserDiscordId == MemberId));
        await _gateway.StoredAsync(db => db.GuildScheduledEvents.Where(s => s.UserCount == 1));

        await _gateway.SendAsync("GUILD_SCHEDULED_EVENT_USER_REMOVE", user);
        await _gateway.StoredAsync(db => db.ScheduledEvents.Where(s => s.EventType == ScheduledEventEventType.UserRemoved && s.UserDiscordId == MemberId));
        await _gateway.StoredAsync(db => db.GuildScheduledEvents.Where(s => s.UserCount == 0));
    }

    [Fact]
    public async Task AutoModRule_StoresTheWholeRuleAndOneRawRow()
    {
        await _gateway.SendAsync("AUTO_MODERATION_RULE_CREATE", Rule("spam"));
        var created = await _gateway.StoredAsync(db => db.AutoModRuleEvents);
        Assert.Equal((81UL, OwnerId, "spam", 1, true), (created.RuleDiscordId, created.CreatorDiscordId, created.Name, created.TriggerType, created.IsEnabled));
        Assert.Contains("\"21\"", created.ActionsJson);

        var rule = await _gateway.StoredAsync(db => db.AutoModRules);
        Assert.Contains("brzydkie", rule.TriggerMetadataJson);
        AssertJson("""["31"]""", rule.ExemptRolesJson);
        AssertJson("""["22"]""", rule.ExemptChannelsJson);

        await _gateway.SendAsync("AUTO_MODERATION_RULE_UPDATE", Rule("spam 2"));
        await _gateway.StoredAsync(db => db.AutoModRules.Where(r => r.Name == "spam 2"));
        await _gateway.StoredAsync(db => db.AutoModEvents.Where(r => r.EventType == AutoModEventType.RuleUpdated && r.RuleName == "spam 2"));

        await _gateway.SendAsync("AUTO_MODERATION_RULE_DELETE", Rule("spam 2"));
        await _gateway.StoredAsync(db => db.AutoModRules.Where(r => r.IsDeleted));
        await _gateway.StoredAsync(db => db.AutoModRuleEvents.Where(r => r.EventType == AutoModRuleEventType.Deleted && r.RawEventJson != null));
        await _gateway.StoredAsync(db => db.AutoModEvents.Where(r => r.EventType == AutoModEventType.RuleDeleted));
        Assert.Equal(3, await _gateway.NewContext().RawEventLogs.CountAsync(r => r.EventType.StartsWith("AutoMod")));
    }

    [Fact]
    public async Task AutoModRule_AnUpdateOfAnUnseenRuleStoresIt()
    {
        await _gateway.SendAsync("AUTO_MODERATION_RULE_UPDATE", Rule("spam"));

        await _gateway.StoredAsync(db => db.AutoModRules.Where(r => r.DiscordId == 81 && r.Name == "spam"));
    }

    [Fact]
    public async Task AutoModAction()
    {
        await _gateway.SendAsync("AUTO_MODERATION_ACTION_EXECUTION", """
            {"guild_id":"1","action":{"type":1,"metadata":{} },"rule_id":"81","rule_trigger_type":1,"user_id":"12","channel_id":"21","message_id":"500",
             "alert_system_message_id":"501","content":"brzydkie słowo","matched_keyword":"brzydkie","matched_content":"brzydkie"}
            """);

        var row = await _gateway.StoredAsync(db => db.AutoModEvents);
        Assert.Equal((81UL, MemberId, TextChannelId, 500UL, 501UL, "brzydkie słowo", "brzydkie", "brzydkie"),
            (row.RuleDiscordId, row.UserDiscordId, row.ChannelDiscordId, row.MessageDiscordId, row.AlertSystemMessageDiscordId, row.Content, row.MatchedKeyword, row.MatchedContent));
    }

    [Fact]
    public async Task Integration_CreateUpdateDelete()
    {
        await _gateway.SendAsync("INTEGRATION_CREATE", Integration("Twitch"));
        await _gateway.StoredAsync(db => db.IntegrationEvents.Where(i => i.EventType == IntegrationEventType.Created && i.Name == "Twitch" && i.Type == "twitch"));
        var row = await _gateway.StoredAsync(db => db.Integrations);
        Assert.Equal((91UL, "Twitch", "twitch", true, RoleId, 1, 7),
            (row.DiscordId, row.Name, row.Type, row.IsEnabled, row.RoleDiscordId, row.ExpireBehavior, row.ExpireGracePeriod));

        await _gateway.SendAsync("INTEGRATION_UPDATE", Integration("Twitch 2"));
        await _gateway.StoredAsync(db => db.Integrations.Where(i => i.Name == "Twitch 2"));

        await _gateway.SendAsync("INTEGRATION_DELETE", """{"id":"91","guild_id":"1","application_id":"92"}""");
        await _gateway.StoredAsync(db => db.IntegrationEvents.Where(i => i.EventType == IntegrationEventType.Deleted && i.ApplicationDiscordId == 92));
        await _gateway.StoredAsync(db => db.Integrations.Where(i => i.IsDeleted));
    }

    [Fact]
    public async Task Integration_AnUpdateOfAnUnseenIntegrationStoresIt()
    {
        await _gateway.SendAsync("INTEGRATION_UPDATE", Integration("Twitch"));

        await _gateway.StoredAsync(db => db.Integrations.Where(i => i.DiscordId == 91));
    }

    [Fact]
    public async Task Ban_AddAndRemove()
    {
        const string ban = """{"guild_id":"1","user":{"id":"12","username":"ola","discriminator":"0"} }""";
        await _gateway.SendAsync("GUILD_BAN_ADD", ban);
        await _gateway.StoredAsync(db => db.BanEvents.Where(b => b.EventType == BanEventType.Added && b.UserDiscordId == MemberId));
        await _gateway.StoredAsync(db => db.Bans.Where(b => b.IsActive && b.User.DiscordId == MemberId));
        await _gateway.StoredAsync(db => db.MemberEvents.Where(m => m.EventType == MemberEventType.Banned && m.UserDiscordId == MemberId && m.RawEventJson != null));

        await _gateway.SendAsync("GUILD_BAN_REMOVE", ban);
        await _gateway.StoredAsync(db => db.BanEvents.Where(b => b.EventType == BanEventType.Removed && b.UserDiscordId == MemberId));
        await _gateway.StoredAsync(db => db.Bans.Where(b => !b.IsActive && b.UnbannedAtUtc != null));
        await _gateway.StoredAsync(db => db.MemberEvents.Where(m => m.EventType == MemberEventType.Unbanned));
        Assert.Equal(2, await _gateway.NewContext().RawEventLogs.CountAsync(r => r.EventType.StartsWith("GuildBan")));
    }

    [Fact]
    public async Task ChannelPins()
    {
        await _gateway.SendAsync("CHANNEL_PINS_UPDATE", """{"guild_id":"1","channel_id":"21","last_pin_timestamp":"2026-12-23T10:00:00+00:00"}""");

        var row = await _gateway.StoredAsync(db => db.PinEvents);
        Assert.Equal((TextChannelId, (DateTime?)new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc)), (row.ChannelDiscordId, row.LastPinTimestampUtc));
        await _gateway.StoredAsync(db => db.ChannelEvents.Where(c => c.EventType == ChannelEventType.PinsUpdated && c.ChannelDiscordId == TextChannelId && c.RawEventJson != null));
        Assert.Equal(1, await _gateway.NewContext().RawEventLogs.CountAsync(r => r.EventType.StartsWith("ChannelPins")));
    }

    [Fact]
    public async Task Stickers_AChangedTagIsAnUpdate()
    {
        await _gateway.SendAsync("GUILD_STICKERS_UPDATE", """
            {"guild_id":"1","stickers":[{"id":"51","name":"naklejka","tags":"y","type":2,"format_type":1,"available":true,"guild_id":"1"},
                                        {"id":"52","name":"nowa","tags":"z","type":2,"format_type":1,"available":true,"guild_id":"1"}]}
            """);

        var row = await _gateway.StoredAsync(db => db.StickerEvents);
        Assert.Contains("nowa", row.StickersAddedJson);
        Assert.Contains("\"TagsAfter\": \"y\"", row.StickersUpdatedJson);
        Assert.Null(row.StickersRemovedJson);
        await _gateway.StoredAsync(db => db.Stickers.Where(s => s.DiscordId == 52 && s.Name == "nowa"));

        await _gateway.SendAsync("GUILD_STICKERS_UPDATE", """{"guild_id":"1","stickers":[]}""");
        await _gateway.StoredManyAsync(db => db.Stickers.Where(s => s.IsDeleted), count: 2);
    }

    [Fact]
    public async Task GuildOutage_HasAStartAndAnEnd()
    {
        await _gateway.SendAsync("GUILD_DELETE", """{"id":"1","unavailable":true}""");
        await _gateway.StoredAsync(db => db.GuildEvents.Where(g => g.EventType == GuildEventType.Unavailable && g.GuildDiscordId == GuildId));
        Assert.Null((await _gateway.StoredAsync(db => db.Guilds)).LeftAtUtc);

        await _gateway.SendAsync("GUILD_CREATE", BackAgain);
        var end = await _gateway.StoredAsync(db => db.GuildEvents.Where(g => g.EventType == GuildEventType.Available));

        // The end is the arrival of the event, so it is not later than the sync of the guild.
        var sync = await _gateway.StoredAsync(db => db.RawEventLogs.Where(r => r.EventType == "GuildCreated" && r.ReceivedAtUtc >= end.ReceivedAtUtc));
        Assert.True(end.EventTimestampUtc <= sync.ReceivedAtUtc);
        AssertJson("""{"guildId":1}""", end.RawEventJson);
    }

    [Fact]
    public async Task GuildOutage_ThatEndedWithLeaving_IsNoRecoveryOnTheNextConnection()
    {
        await using (var db = _gateway.NewContext())
        {
            db.GuildEvents.AddRange(
                new GuildEventEntity { GuildDiscordId = GuildId, EventType = GuildEventType.Unavailable, EventTimestampUtc = DateTime.UtcNow.AddMinutes(-2) },
                new GuildEventEntity { GuildDiscordId = GuildId, EventType = GuildEventType.Left, EventTimestampUtc = DateTime.UtcNow.AddMinutes(-1) });
            await db.SaveChangesAsync();
        }

        var start = DateTime.UtcNow;
        await _gateway.SendAsync("GUILD_CREATE", BackAgain);

        // The raw row of the sync comes after the check for an open outage.
        await _gateway.StoredAsync(db => db.RawEventLogs.Where(r => r.EventType == "GuildCreated" && r.ReceivedAtUtc >= start));
        await using var verify = _gateway.NewContext();
        Assert.False(await verify.GuildEvents.AnyAsync(g => g.EventType == GuildEventType.Available));
    }

    [Fact]
    public async Task GuildLeft()
    {
        await _gateway.SendAsync("GUILD_DELETE", """{"id":"1"}""");

        await _gateway.StoredAsync(db => db.GuildEvents.Where(g => g.EventType == GuildEventType.Left && g.GuildDiscordId == GuildId));
        Assert.NotNull((await _gateway.StoredAsync(db => db.Guilds)).LeftAtUtc);
    }

    private const string BackAgain = """
        {"id":"1","name":"Serwer","owner_id":"11","member_count":0,"presences":[],"voice_states":[],"threads":[],"stage_instances":[],
         "guild_scheduled_events":[],"channels":[],"roles":[],"emojis":[],"stickers":[],"members":[]}
        """;

    private static string Stage(string topic) => $$"""
        {"id":"61","guild_id":"{{GuildId}}","channel_id":"{{StageChannelId}}","topic":"{{topic}}","privacy_level":2,"discoverable_disabled":true}
        """;

    private static string Scheduled(int status) => $$"""
        {"id":"71","guild_id":"{{GuildId}}","channel_id":"{{VoiceChannelId}}","creator_id":"{{OwnerId}}","name":"granie","description":"opis",
         "scheduled_start_time":"2026-12-24T18:00:00+00:00","scheduled_end_time":null,"privacy_level":2,"status":{{status}},"entity_type":2,
         "entity_id":null,"entity_metadata":null}
        """;

    private static string Rule(string name) => $$"""
        {"id":"81","guild_id":"{{GuildId}}","name":"{{name}}","creator_id":"{{OwnerId}}","event_type":1,"trigger_type":1,
         "trigger_metadata":{"keyword_filter":["brzydkie"],"regex_patterns":[],"allow_list":[]},
         "actions":[{"type":2,"metadata":{"channel_id":"{{TextChannelId}}"} }],"enabled":true,
         "exempt_roles":["{{RoleId}}"],"exempt_channels":["{{VoiceChannelId}}"]}
        """;

    private static string Integration(string name) => $$"""
        {"id":"91","guild_id":"{{GuildId}}","name":"{{name}}","type":"twitch","enabled":true,"syncing":false,"role_id":"{{RoleId}}",
         "expire_behavior":1,"expire_grace_period":7,"account":{"id":"a","name":"a"} }
        """;
}
