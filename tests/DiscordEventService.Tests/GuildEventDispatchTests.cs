using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static DiscordEventService.Tests.GatewayHarness;

namespace DiscordEventService.Tests;

// The everyday events of a guild: Discord's text goes in, the stored columns come out.
public sealed class GuildEventDispatchTests : IAsyncLifetime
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
    public async Task GuildCreate_StoresTheGuildItsChannelsAndRoles()
    {
        var guild = await _gateway.StoredAsync(db => db.Guilds);
        Assert.Equal((GuildId, "Serwer", OwnerId), (guild.DiscordId, guild.Name, guild.OwnerId));
        await _gateway.StoredAsync(db => db.Channels.Where(c => c.DiscordId == VoiceChannelId && c.Name == "głos" && c.Bitrate == 64000));
        await _gateway.StoredAsync(db => db.Roles.Where(r => r.DiscordId == RoleId && r.Name == "rola" && r.Permissions == 8 && r.Color == 255));
    }

    [Fact]
    public async Task Channel_CreateAndDelete()
    {
        const string channel = """{"id":"24","guild_id":"1","type":0,"name":"nowy","topic":"o czym","position":5,"permission_overwrites":[]}""";
        await _gateway.SendAsync("CHANNEL_CREATE", channel);
        await _gateway.StoredAsync(db => db.ChannelEvents.Where(c =>
            c.EventType == ChannelEventType.Created && c.ChannelDiscordId == 24 && c.NameAfter == "nowy" && c.TopicAfter == "o czym"));
        await _gateway.StoredAsync(db => db.Channels.Where(c => c.DiscordId == 24 && c.Name == "nowy" && c.Topic == "o czym"));

        await _gateway.SendAsync("CHANNEL_DELETE", channel);
        await _gateway.StoredAsync(db => db.ChannelEvents.Where(c => c.EventType == ChannelEventType.Deleted && c.NameBefore == "nowy"));
        await _gateway.StoredAsync(db => db.Channels.Where(c => c.DiscordId == 24 && c.IsDeleted));
    }

    [Fact]
    public async Task Role_CreateAndDelete()
    {
        await _gateway.SendAsync("GUILD_ROLE_CREATE", """
            {"guild_id":"1","role":{"id":"32","name":"nowa","permissions":"1024","position":2,"color":7,"hoist":false,"mentionable":true,"colors":{"primary_color":7} } }
            """);
        await _gateway.StoredAsync(db => db.RoleEvents.Where(r =>
            r.EventType == RoleEventType.Created && r.NameAfter == "nowa" && r.ColorAfter == 7 && r.PermissionsAfter == 1024));
        await _gateway.StoredAsync(db => db.Roles.Where(r => r.DiscordId == 32 && r.Name == "nowa"));

        await _gateway.SendAsync("GUILD_ROLE_DELETE", """{"guild_id":"1","role_id":"32"}""");
        await _gateway.StoredAsync(db => db.RoleEvents.Where(r => r.EventType == RoleEventType.Deleted && r.NameBefore == "nowa" && r.PermissionsBefore == 1024));
        await _gateway.StoredAsync(db => db.Roles.Where(r => r.DiscordId == 32 && r.IsDeleted));
    }

    [Fact]
    public async Task Member_JoinUpdateLeave()
    {
        const string user = """{"id":"13","username":"nowy","global_name":"Nowy","discriminator":"0","avatar":"x"}""";
        await _gateway.SendAsync("GUILD_MEMBER_ADD", $$"""{"guild_id":"1","user":{{user}},"roles":[],"joined_at":"2026-12-23T10:00:00Z","pending":true}""");
        await _gateway.StoredAsync(db => db.MemberEvents.Where(m => m.EventType == MemberEventType.Joined && m.UserDiscordId == 13));
        await _gateway.StoredAsync(db => db.Members.Where(m => m.User.DiscordId == 13 && m.User.GlobalName == "Nowy" && m.User.AvatarHash == "x"));

        await _gateway.SendAsync("GUILD_MEMBER_UPDATE", $$"""
            {"guild_id":"1","user":{{user}},"roles":["31"],"nick":"Nowszy","avatar":"g1","joined_at":"2026-12-23T10:00:00Z","pending":false,
             "communication_disabled_until":"2027-01-01T00:00:00+00:00"}
            """);
        var updated = await _gateway.StoredAsync(db => db.MemberEvents.Where(m => m.EventType == MemberEventType.Updated));
        Assert.Equal((null, "Nowszy", "g1", true, false), (updated.NicknameBefore, updated.NicknameAfter, updated.GuildAvatarHashAfter, updated.IsPendingBefore, updated.IsPendingAfter));
        Assert.Equal(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), updated.TimeoutUntilUtc);
        Assert.Contains("31", updated.RolesAddedJson);
        Assert.Null(updated.RolesRemovedJson);
        await _gateway.StoredAsync(db => db.MemberRoleSnapshots.Where(r => r.RoleDiscordId == RoleId && r.RevokedAtUtc == null));

        await _gateway.SendAsync("GUILD_MEMBER_REMOVE", $$"""{"guild_id":"1","user":{{user}} }""");
        await _gateway.StoredAsync(db => db.MemberEvents.Where(m => m.EventType == MemberEventType.Left && m.UserDiscordId == 13));
    }

    [Fact]
    public async Task MembersChunk()
    {
        await _gateway.SendAsync("GUILD_MEMBERS_CHUNK", """
            {"guild_id":"1","chunk_index":0,"chunk_count":1,"nonce":"n","not_found":["77"],"presences":[],
             "members":[{"user":{"id":"14","username":"ktoś","discriminator":"0"},"roles":[],"joined_at":"2026-01-01T00:00:00Z"}]}
            """);

        var row = await _gateway.StoredAsync(db => db.GuildMembersChunkEvents);
        Assert.Equal((0, 1, 1, "n"), (row.ChunkIndex, row.ChunkCount, row.MemberCount, row.Nonce));
        AssertJson("""["14"]""", row.MemberIdsJson);
        AssertJson("""["77"]""", row.NotFoundIdsJson);
    }

    [Fact]
    public async Task Message_DeleteAndBulkDelete()
    {
        foreach (var id in new[] { 500, 501, 502 })
        {
            await _gateway.SendAsync("MESSAGE_CREATE", $$"""
                {"id":"{{id}}","guild_id":"1","channel_id":"21","type":0,"content":"tekst {{id}}","timestamp":"2026-12-23T10:00:00+00:00","edited_timestamp":null,
                 "author":{"id":"12","username":"ola","discriminator":"0"},"member":{"roles":[],"joined_at":"2026-01-02T00:00:00Z"},
                 "attachments":[],"embeds":[],"mentions":[],"mention_roles":[],"mention_everyone":false,"tts":false,"pinned":false}
                """);
        }
        await _gateway.StoredManyAsync(db => db.Messages, count: 3);

        await _gateway.SendAsync("MESSAGE_DELETE", """{"id":"500","guild_id":"1","channel_id":"21"}""");
        await _gateway.StoredAsync(db => db.MessageEvents.Where(m => m.EventType == MessageEventType.Deleted && m.MessageDiscordId == 500));
        await _gateway.StoredAsync(db => db.Messages.Where(m => m.IsDeleted && m.Content == "tekst 500"));

        await _gateway.SendAsync("MESSAGE_DELETE_BULK", """{"ids":["501","502"],"guild_id":"1","channel_id":"21"}""");
        await _gateway.StoredManyAsync(db => db.MessageEvents.Where(m => m.EventType == MessageEventType.BulkDeleted), count: 2);
        await _gateway.StoredManyAsync(db => db.Messages.Where(m => m.IsDeleted), count: 3);
    }

    [Fact]
    public async Task Reaction_AddRemoveClear()
    {
        const string head = """ "guild_id":"1","channel_id":"21","message_id":"500" """;
        const string custom = """ "emoji":{"id":"41","name":"wojak","animated":true} """;

        await _gateway.SendAsync("MESSAGE_REACTION_ADD", $$"""
            { {{head}},{{custom}},"user_id":"12","burst":true,"type":1,"message_author_id":"11",
             "member":{"user":{"id":"12","username":"ola","discriminator":"0"},"roles":[],"joined_at":"2026-01-02T00:00:00Z"} }
            """);
        var added = await _gateway.StoredAsync(db => db.ReactionEvents.Where(r => r.EventType == ReactionEventType.Added));
        Assert.Equal((500UL, TextChannelId, MemberId, (ulong?)EmojiId, "wojak", true),
            (added.MessageDiscordId, added.ChannelDiscordId, added.UserDiscordId, added.EmoteDiscordId, added.EmoteName, added.IsBurst));

        await _gateway.SendAsync("MESSAGE_REACTION_REMOVE", $$"""{ {{head}},"user_id":"12","burst":false,"type":0,"emoji":{"id":null,"name":"👍"} }""");
        await _gateway.StoredAsync(db => db.ReactionEvents.Where(r =>
            r.EventType == ReactionEventType.Removed && r.EmoteName == "👍" && r.EmoteDiscordId == 0 && r.UserDiscordId == MemberId && !r.IsBurst));

        await _gateway.SendAsync("MESSAGE_REACTION_REMOVE_EMOJI", $$"""{ {{head}},{{custom}} }""");
        await _gateway.StoredAsync(db => db.ReactionEvents.Where(r => r.EventType == ReactionEventType.EmojiCleared && r.EmoteDiscordId == EmojiId));

        await _gateway.SendAsync("MESSAGE_REACTION_REMOVE_ALL", $$"""{ {{head}} }""");
        await _gateway.StoredAsync(db => db.ReactionEvents.Where(r => r.EventType == ReactionEventType.Cleared && r.MessageDiscordId == 500));
    }

    [Fact]
    public async Task PollVote_AddAndRemove()
    {
        const string vote = """{"guild_id":"1","channel_id":"21","message_id":"500","user_id":"12","answer_id":2}""";
        await _gateway.SendAsync("MESSAGE_POLL_VOTE_ADD", vote);
        await _gateway.StoredAsync(db => db.PollEvents.Where(p =>
            p.EventType == PollEventType.VoteAdded && p.AnswerId == 2 && p.UserDiscordId == MemberId && p.MessageDiscordId == 500 && p.ChannelDiscordId == TextChannelId));

        await _gateway.SendAsync("MESSAGE_POLL_VOTE_REMOVE", vote);
        await _gateway.StoredAsync(db => db.PollEvents.Where(p => p.EventType == PollEventType.VoteRemoved && p.AnswerId == 2));
    }

    [Fact]
    public async Task Emojis()
    {
        await _gateway.SendAsync("GUILD_EMOJIS_UPDATE", """
            {"guild_id":"1","emojis":[{"id":"41","name":"wojak2","animated":false,"available":true},{"id":"42","name":"nowe","animated":true,"available":true}]}
            """);
        var row = await _gateway.StoredAsync(db => db.EmojiEvents);
        Assert.Contains("nowe", row.EmojisAddedJson);
        Assert.Contains("wojak2", row.EmojisUpdatedJson);
        Assert.Null(row.EmojisRemovedJson);
        await _gateway.StoredAsync(db => db.Emotes.Where(e => e.DiscordId == 42 && e.IsAnimated));

        await _gateway.SendAsync("GUILD_EMOJIS_UPDATE", """{"guild_id":"1","emojis":[]}""");
        await _gateway.StoredManyAsync(db => db.Emotes.Where(e => e.IsDeleted), count: 2);
    }

    [Fact]
    public async Task Invite_CreateAndDelete()
    {
        await _gateway.SendAsync("INVITE_CREATE", """
            {"guild_id":"1","channel_id":"21","code":"abc","created_at":"2026-12-23T10:00:00+00:00","max_age":3600,"max_uses":5,"uses":0,"temporary":true,
             "inviter":{"id":"12","username":"ola","discriminator":"0"} }
            """);
        var created = await _gateway.StoredAsync(db => db.InviteEvents.Where(i => i.EventType == InviteEventType.Created));
        Assert.Equal(("abc", TextChannelId, (ulong?)MemberId, 3600, 5, true),
            (created.Code, created.ChannelDiscordId, created.InviterDiscordId, created.MaxAge, created.MaxUses, created.IsTemporary));
        await _gateway.StoredAsync(db => db.Invites.Where(i => i.Code == "abc" && i.MaxUses == 5 && i.Inviter!.DiscordId == MemberId));

        await _gateway.SendAsync("INVITE_DELETE", """{"guild_id":"1","channel_id":"21","code":"abc"}""");
        await _gateway.StoredAsync(db => db.InviteEvents.Where(i => i.EventType == InviteEventType.Deleted && i.Code == "abc"));
        await _gateway.StoredAsync(db => db.Invites.Where(i => i.IsDeleted));
    }

    [Fact]
    public async Task Thread_CreateUpdateMembersDelete()
    {
        await _gateway.SendAsync("THREAD_CREATE", Thread("wątek", archived: false));
        await _gateway.StoredAsync(db => db.ThreadEvents.Where(t =>
            t.EventType == ThreadEventType.Created && t.ThreadDiscordId == 25 && t.Name == "wątek" && t.ParentChannelDiscordId == TextChannelId && t.OwnerDiscordId == MemberId));

        await _gateway.SendAsync("THREAD_UPDATE", Thread("wątek 2", archived: true));
        await _gateway.StoredAsync(db => db.ThreadEvents.Where(t => t.EventType == ThreadEventType.Updated && t.Name == "wątek 2" && t.IsArchived));

        await _gateway.SendAsync("THREAD_MEMBERS_UPDATE", """
            {"id":"25","guild_id":"1","member_count":1,"added_members":[{"id":"25","user_id":"11","join_timestamp":"2026-12-23T10:00:00+00:00","flags":0}],"removed_member_ids":["12"]}
            """);
        var members = await _gateway.StoredAsync(db => db.ThreadEvents.Where(t => t.EventType == ThreadEventType.MembersUpdated));
        Assert.Contains("11", members.MembersAddedJson);
        Assert.Contains("12", members.MembersRemovedJson);

        await _gateway.SendAsync("THREAD_DELETE", """{"id":"25","guild_id":"1","parent_id":"21","type":11}""");
        await _gateway.StoredAsync(db => db.ThreadEvents.Where(t => t.EventType == ThreadEventType.Deleted && t.ThreadDiscordId == 25));
    }

    [Fact]
    public async Task ThreadListSync()
    {
        await _gateway.SendAsync("THREAD_LIST_SYNC", $$"""
            {"guild_id":"1","channel_ids":["21"],"threads":[{{Thread("wątek", archived: false)}}],
             "members":[{"id":"25","user_id":"99","join_timestamp":"2026-12-23T10:00:00+00:00","flags":0}]}
            """);

        var row = await _gateway.StoredAsync(db => db.ThreadSyncEvents);
        Assert.Equal((GuildId, 1), (row.GuildDiscordId, row.ThreadCount));
        Assert.Contains("25", row.ThreadIdsJson);
        Assert.Contains("21", row.ChannelIdsJson);
    }

    [Fact]
    public async Task Typing()
    {
        await _gateway.SendAsync("TYPING_START", """
            {"guild_id":"1","channel_id":"21","user_id":"12","timestamp":1766484000,
             "member":{"user":{"id":"12","username":"ola","discriminator":"0"},"roles":[],"joined_at":"2026-01-02T00:00:00Z"} }
            """);

        var row = await _gateway.StoredAsync(db => db.TypingEvents);
        Assert.Equal((MemberId, TextChannelId, (ulong?)GuildId, DateTimeOffset.FromUnixTimeSeconds(1766484000).UtcDateTime),
            (row.UserDiscordId, row.ChannelDiscordId, row.GuildDiscordId, row.StartedAtUtc));
    }

    [Fact]
    public async Task Webhooks()
    {
        await _gateway.SendAsync("WEBHOOKS_UPDATE", """{"guild_id":"1","channel_id":"21"}""");

        await _gateway.StoredAsync(db => db.WebhookEvents.Where(w => w.GuildDiscordId == GuildId && w.ChannelDiscordId == TextChannelId));
    }

    [Fact]
    public async Task Voice_JoinChangeMoveLeave()
    {
        await _gateway.SendAsync("VOICE_STATE_UPDATE", Voice("\"22\"", selfMute: false));
        await _gateway.StoredAsync(db => db.VoiceStateEvents.Where(v =>
            v.EventType == VoiceEventType.Joined && v.UserDiscordId == MemberId && v.ChannelDiscordIdBefore == null && v.ChannelDiscordIdAfter == VoiceChannelId && v.SessionId == "vs"));

        await _gateway.SendAsync("VOICE_STATE_UPDATE", Voice("\"22\"", selfMute: true));
        await _gateway.StoredAsync(db => db.VoiceStateEvents.Where(v => v.EventType == VoiceEventType.StateChanged && !v.WasSelfMuted && v.IsSelfMuted));

        await _gateway.SendAsync("VOICE_STATE_UPDATE", Voice("\"23\"", selfMute: true));
        await _gateway.StoredAsync(db => db.VoiceStateEvents.Where(v =>
            v.EventType == VoiceEventType.Moved && v.ChannelDiscordIdBefore == VoiceChannelId && v.ChannelDiscordIdAfter == StageChannelId));

        await _gateway.SendAsync("VOICE_STATE_UPDATE", Voice("null", selfMute: true));
        await _gateway.StoredAsync(db => db.VoiceStateEvents.Where(v =>
            v.EventType == VoiceEventType.Left && v.ChannelDiscordIdBefore == StageChannelId && v.ChannelDiscordIdAfter == null));
    }

    [Fact]
    public async Task VoiceServer_StoresNoToken()
    {
        await _gateway.SendAsync("VOICE_SERVER_UPDATE", """{"guild_id":"1","endpoint":"rotterdam1.discord.media:443","token":"tajny"}""");

        var row = await _gateway.StoredAsync(db => db.VoiceServerEvents);
        Assert.Equal("rotterdam1.discord.media:443", row.Endpoint);
        Assert.DoesNotContain("tajny", row.RawEventJson);
    }

    [Fact]
    public async Task Presence_AGameASongAndTheOfflineExit()
    {
        await _gateway.SendAsync("PRESENCE_UPDATE", """
            {"guild_id":"1","user":{"id":"12"},"status":"online","client_status":{"desktop":"online"},"activities":[]}
            """);
        await _gateway.SendAsync("PRESENCE_UPDATE", """
            {"guild_id":"1","user":{"id":"12"},"status":"online","client_status":{"desktop":"online"},"activities":[
              {"id":"g","type":0,"name":"Factorio","details":"fabryka","state":"solo","created_at":1766484000000,"timestamps":{"start":1766484000000},"application_id":"600"},
              {"id":"spotify:1","type":2,"name":"Spotify","details":"Piosenka","state":"Zespół","created_at":1766484000000,"sync_id":"track1",
               "timestamps":{"start":1766484000000,"end":1766484180000},"party":{"id":"spotify:12"},
               "assets":{"large_image":"spotify:img","large_text":"Płyta"} }]}
            """);
        await _gateway.StoredAsync(db => db.Activities.Where(a => a.Name == "Factorio" && a.Details == "fabryka" && a.State == "solo" && a.IsActive));
        await _gateway.StoredAsync(db => db.Activities.Where(a => a.SpotifySongTitle == "Piosenka" && a.SpotifyTrackId == "track1" && a.IsActive));

        await _gateway.SendAsync("PRESENCE_UPDATE", """
            {"guild_id":"1","user":{"id":"12"},"status":"offline","client_status":{},"activities":[]}
            """);
        await _gateway.StoredManyAsync(db => db.Activities.Where(a => !a.IsActive && a.EndedAtUtc != null), count: 2);
        await _gateway.StoredAsync(db => db.PresenceEvents.Where(p => p.DesktopStatusBefore != 0 && p.DesktopStatusAfter == 0));
    }

    [Fact]
    public async Task Resumed_EndsTheGatewayDisconnect()
    {
        await using (var db = _gateway.NewContext())
        {
            db.BotDowntimeIntervals.Add(new BotDowntimeIntervalEntity
            {
                Type = BotDowntimeType.GatewayDisconnect,
                DetectionMethod = BotDowntimeDetectionMethod.GatewayEvent,
                StartedAtUtc = DateTime.UtcNow.AddMinutes(-1),
            });
            await db.SaveChangesAsync();
        }

        await _gateway.SendAsync("RESUMED", "{}");

        await _gateway.StoredAsync(db => db.BotDowntimeIntervals.Where(d => d.EndedAtUtc != null));
    }

    // Only the two handlers. A real disconnect sends no event: GatewayGapTrackerTests.
    [Fact]
    public async Task SocketClosedAndGuildDownloadCompletedHandlers_OpenAndCloseADowntime()
    {
        await _gateway.CloseSocketAsync();
        var row = await _gateway.StoredAsync(db => db.BotDowntimeIntervals);
        Assert.Equal(
            (BotDowntimeType.GatewayDisconnect, BotDowntimeDetectionMethod.GatewayEvent, null, "socket closed: code=4000 message=test"),
            (row.Type, row.DetectionMethod, row.EndedAtUtc, row.Notes));

        await _gateway.CompleteGuildDownloadAsync();
        await _gateway.StoredAsync(db => db.BotDowntimeIntervals.Where(d => d.EndedAtUtc != null));
    }

    // The columns of audit_log_events come from the frame: GatewayFrameTests.
    [Fact]
    public async Task AuditLogEntry_IsInTheRawLog()
    {
        await _gateway.SendAsync("GUILD_AUDIT_LOG_ENTRY_CREATE", """
            {"id":"175928847299117063","guild_id":"1","user_id":"11","target_id":"31","action_type":31,"changes":[{"key":"hoist","old_value":false,"new_value":true}]}
            """);

        await _gateway.StoredAsync(db => db.RawEventLogs.Where(r => r.EventType == "GuildAuditLogCreated" && r.UserDiscordId == OwnerId));
    }

    private static string Thread(string name, bool archived) => $$"""
        {"id":"25","guild_id":"1","parent_id":"21","owner_id":"12","type":11,"name":"{{name}}","message_count":0,"member_count":1,
         "thread_metadata":{"archived":{{(archived ? "true" : "false")}},"auto_archive_duration":1440,"archive_timestamp":"2026-12-23T10:00:00+00:00","locked":false} }
        """;

    private static string Voice(string channelId, bool selfMute) => $$"""
        {"guild_id":"1","channel_id":{{channelId}},"user_id":"12","session_id":"vs","deaf":false,"mute":false,"self_deaf":false,
         "self_mute":{{(selfMute ? "true" : "false")}},"self_video":false,"suppress":false,"request_to_speak_timestamp":null,
         "member":{"user":{"id":"12","username":"ola","discriminator":"0"},"roles":[],"joined_at":"2026-01-02T00:00:00Z"} }
        """;
}
