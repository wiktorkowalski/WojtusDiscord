using DiscordEventService.Data.Entities.Events;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static DiscordEventService.Tests.GatewayHarness;

namespace DiscordEventService.Tests;

public sealed class ChannelDispatchTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private GatewayHarness _gateway = null!;

    public async Task InitializeAsync() => _gateway = await StartAsync(fixture.ConnectionString);

    public async Task DisposeAsync() => await _gateway.DisposeAsync();

    [Fact]
    public async Task VoiceChannelStatusUpdate_StoresTheStatusAndItsRemoval()
    {
        await _gateway.SendAsync("VOICE_CHANNEL_STATUS_UPDATE", $$"""{"id":"{{VoiceChannelId}}","guild_id":"{{GuildId}}","status":"gramy w Factorio"}""");
        var set = await _gateway.StoredAsync(db => db.ChannelEvents.Where(c => c.EventType == ChannelEventType.VoiceStatusUpdated && c.VoiceStatus != null));

        await _gateway.SendAsync("VOICE_CHANNEL_STATUS_UPDATE", $$"""{"id":"{{VoiceChannelId}}","guild_id":"{{GuildId}}","status":""}""");
        await _gateway.StoredAsync(db => db.ChannelEvents.Where(c => c.EventType == ChannelEventType.VoiceStatusUpdated && c.VoiceStatus == null));

        Assert.Equal((VoiceChannelId, GuildId, 2, "gramy w Factorio"), (set.ChannelDiscordId, set.GuildDiscordId, set.ChannelType, set.VoiceStatus));
    }

    [Fact]
    public async Task VoiceChannelStartTimeUpdate_StoresTheStartAndTheEnd()
    {
        await _gateway.SendAsync("VOICE_CHANNEL_START_TIME_UPDATE", $$"""{"id":"{{VoiceChannelId}}","guild_id":"{{GuildId}}","voice_start_time":1766000000}""");
        var started = await _gateway.StoredAsync(db => db.ChannelEvents.Where(c => c.EventType == ChannelEventType.VoiceStartTimeUpdated && c.VoiceStartedAtUtc != null));

        await _gateway.SendAsync("VOICE_CHANNEL_START_TIME_UPDATE", $$"""{"id":"{{VoiceChannelId}}","guild_id":"{{GuildId}}","voice_start_time":null}""");
        await _gateway.StoredAsync(db => db.ChannelEvents.Where(c => c.EventType == ChannelEventType.VoiceStartTimeUpdated && c.VoiceStartedAtUtc == null));

        Assert.Equal((VoiceChannelId, DateTimeOffset.FromUnixTimeSeconds(1766000000).UtcDateTime), (started.ChannelDiscordId, started.VoiceStartedAtUtc));
    }

    [Fact]
    public async Task ChannelUpdate_StoresEveryChangedSetting()
    {
        await _gateway.SendAsync("CHANNEL_UPDATE", $$"""
            {"id":"{{VoiceChannelId}}","guild_id":"{{GuildId}}","type":2,"name":"głos","position":1,"bitrate":96000,"user_limit":5,"nsfw":false,"rtc_region":"rotterdam",
             "rate_limit_per_user":10,"permission_overwrites":[{"id":"{{RoleId}}","type":0,"allow":"1024","deny":"2048"}]}
            """);

        var row = await _gateway.StoredAsync(db => db.ChannelEvents.Where(c => c.EventType == ChannelEventType.Updated && c.ChannelDiscordId == VoiceChannelId));

        AssertJson($$"""
            {"RateLimitPerUser":{"Before":null,"After":10},"Bitrate":{"Before":64000,"After":96000},"UserLimit":{"Before":0,"After":5},
             "VoiceRegion":{"Before":null,"After":"rotterdam"},
             "PermissionOverwrites":{"Before":[],"After":[{"Id":"{{RoleId}}","Type":0,"Allow":"1024","Deny":"2048"}]} }
            """, row.ChangesJson);
        Assert.Null(row.NameAfter);
    }

    [Fact]
    public async Task ChannelUpdate_OfAForum_StoresTheGuidelinesAndTheDefaultReaction()
    {
        const ulong forumId = 28;
        await _gateway.SendAsync("CHANNEL_CREATE", Forum("stare", ""));
        await _gateway.StoredAsync(db => db.ChannelEvents.Where(c => c.EventType == ChannelEventType.Created && c.ChannelDiscordId == forumId));

        await _gateway.SendAsync("CHANNEL_UPDATE", Forum("nowe", ""","default_reaction_emoji":{"emoji_id":null,"emoji_name":"👍"}"""));

        var row = await _gateway.StoredAsync(db => db.ChannelEvents.Where(c => c.EventType == ChannelEventType.Updated && c.ChannelDiscordId == forumId));
        AssertJson("""
            {"Topic":{"Before":"stare","After":"nowe"},"DefaultReaction":{"Before":null,"After":{"EmojiId":null,"EmojiName":"👍"} } }
            """, row.ChangesJson);

        static string Forum(string topic, string more) => $$"""
            {"id":"28","guild_id":"{{GuildId}}","type":15,"name":"forum","position":3,"topic":"{{topic}}","permission_overwrites":[],"available_tags":[]{{more}} }
            """;
    }

    [Fact]
    public async Task ChannelUpdate_ForAChannelThatIsNotCached_IsNoFailure()
    {
        await _gateway.SendAsync("CHANNEL_UPDATE", $$"""{"id":"29","guild_id":"{{GuildId}}","type":0,"name":"nowy","position":4,"permission_overwrites":[]}""");

        await _gateway.StoredAsync(db => db.RawEventLogs.Where(r => r.EventType == "ChannelUpdated" && r.ChannelDiscordId == null));
    }

    [Fact]
    public async Task GuildRoleUpdate_StoresPermissionsAndSettings()
    {
        await _gateway.SendAsync("GUILD_ROLE_UPDATE", $$"""
            {"guild_id":"{{GuildId}}","role":{"id":"{{RoleId}}","name":"rola","permissions":"1032","position":1,"color":255,"hoist":true,"mentionable":false,
             "colors":{"primary_color":255} } }
            """);

        var row = await _gateway.StoredAsync(db => db.RoleEvents.Where(r => r.EventType == RoleEventType.Updated));

        Assert.Equal((8L, 1032L, null), (row.PermissionsBefore, row.PermissionsAfter, row.NameAfter));
        AssertJson("""{"IsHoisted":{"Before":false,"After":true}}""", row.ChangesJson);
    }

    [Fact]
    public async Task GuildUpdate_StoresTheChangedSettings()
    {
        await _gateway.SendAsync("GUILD_UPDATE", $$"""
            {"id":"{{GuildId}}","name":"Serwer","owner_id":"{{OwnerId}}","verification_level":3,"system_channel_id":"{{TextChannelId}}","roles":[],"emojis":[],"stickers":[]}
            """);

        var row = await _gateway.StoredAsync(db => db.GuildEvents.Where(g => g.EventType == GuildEventType.Updated));

        AssertJson($$"""{"VerificationLevel":{"Before":0,"After":3},"SystemChannelId":{"Before":null,"After":"{{TextChannelId}}"} }""", row.ChangesJson);
    }

    [Fact]
    public async Task GuildMemberUpdate_StoresTheOldAvatar()
    {
        await _gateway.SendAsync("GUILD_MEMBER_UPDATE", Member("a1"));
        await _gateway.StoredAsync(db => db.Users.Where(u => u.DiscordId == MemberId && u.AvatarHash == "a1"));

        await _gateway.SendAsync("GUILD_MEMBER_UPDATE", Member("a2"));

        var row = await _gateway.StoredAsync(db => db.UserAvatarHistory.Where(h => h.User.DiscordId == MemberId));
        Assert.Equal(("a1", "a2"), (row.AvatarHashBefore, row.AvatarHashAfter));
        Assert.Empty(await _gateway.NewContext().UserNameHistory.ToListAsync());
    }

    private static string Member(string avatar) => $$"""
        {"guild_id":"{{GuildId}}","roles":[],"joined_at":"2026-01-02T00:00:00Z","user":{"id":"{{MemberId}}","username":"ola","discriminator":"0","avatar":"{{avatar}}"} }
        """;
}
