using System.Text.Json.Nodes;
using DiscordEventService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace DiscordEventService.Tests;

// The one-off repair of the audit and poll rows that were stored without their details. The old texts have the
// shape that prod holds, and the expected values are the ones Discord sent for the same actions on the dev
// server. Every other class starts from the migrated template, where this migration saw empty tables.
// All reads and writes are raw SQL: the EF model fits the newest schema only.
public sealed class RepairOldAuditAndPollRowsMigrationTests
{
    // The id of an audit row starts with its action type. The last four must stay as they are.
    private const string SeedSql = """
        INSERT INTO audit_log_events (id, audit_log_discord_id, guild_discord_id, user_discord_id, action_type,
            target_discord_id, changes_json, options_json, event_timestamp_utc, received_at_utc, raw_event_json)
        SELECT gen_random_uuid(), v.id, 1, 5, v.action_type, v.target, v.changes::jsonb, NULL, now(), now(), v.raw
        FROM (VALUES
            (11, 11, NULL::bigint, NULL, '{"auditLogEntry": {"id": 11, "actionType": 11, "nameChange": {}, "target": {"id": 1585450909591142400, "name": "kanał"}}}'),
            (13, 13, NULL, NULL, '{"auditLogEntry": {"id": 13, "type": {"after": 0, "before": 0}, "target": {"id": 1500588551493128374, "deny": "2048", "type": 1, "allow": null}, "channel": {"id": 1585450909591142400, "name": "kanał"}, "deniedPermissions": {}}}'),
            (14, 14, NULL, NULL, '{"auditLogEntry": {"id": 14, "type": {"after": 0, "before": 0}, "target": {"id": 1500588551493128374, "deny": "2112", "type": 0, "allow": null}, "channel": {"id": 1585450909591142400}}}'),
            (24, 24, NULL, NULL, '{"auditLogEntry": {"id": 24, "muteChange": {}, "nicknameChange": {"after": "nick"}, "target": {"id": 7, "nick": "nick"}}}'),
            (26, 26, NULL, NULL, '{"auditLogEntry": {"id": 26, "channel": {"id": 1585450909591142400}, "userCount": 2}}'),
            (27, 27, NULL, NULL, '{"auditLogEntry": {"id": 27, "userCount": 1}}'),
            (40, 40, NULL, NULL, '{"auditLogEntry": {"id": 40, "codeChange": {"after": "yJtaXwR"}, "maxAgeChange": {}, "maxUsesChange": {}, "usesChange": {}, "temporaryChange": {"after": false}, "channelChange": {"after": {"id": 1585450909591142400, "name": "kanał"}}, "inviterChange": {"after": {"id": 1509294271243485275}, "before": {"id": 0}}, "target": {"code": "yJtaXwR", "max_age": 0, "max_uses": 0, "uses": 0}}}'),
            (60, 60, NULL, NULL, '{"auditLogEntry": {"id": 60, "nameChange": {"after": "emotka"}, "target": {"id": 1585450951852957878, "name": "emotka"}}}'),
            (62, 62, NULL, NULL, '{"auditLogEntry": {"id": 62, "nameChange": {"before": "emotka"}, "target": {"id": 1585450951852957878}}}'),
            (72, 72, NULL, NULL, '{"auditLogEntry": {"id": 72, "member": {"id": 7}, "channel": {"id": 1585450909591142400}, "messageCount": 1, "target": {"id": 5, "username": "moderator"}}}'),
            (110, 110, NULL, NULL, '{"auditLogEntry": {"id": 110, "name": {"after": "wątek"}, "type": {}, "archived": {"after": false}, "locked": {"after": false}, "target": {"id": 1585450949642559541, "type": 11, "parent_id": 1585450908047904850, "thread_metadata": {"auto_archive_duration": 4320}}}}'),
            (241, 24, NULL, NULL, '{"auditLogEntry": {"id": 241, "nicknameChange": {"before": "stary", "after": "nowy"}, "target": {"id": 7}}}'),
            (242, 24, NULL, NULL, '{"auditLogEntry": {"id": 242, "nicknameChange": {"before": "stary"}, "target": {"id": 7}}}'),
            (243, 24, NULL, NULL, '{"auditLogEntry": {"id": 243, "nicknameChange": {}, "timeoutChange": {}, "target": {"id": 7}}}'),
            (141, 14, NULL, NULL, '{"auditLogEntry": {"id": 141, "channel": {"id": 1585450909591142400}}}'),
            (401, 40, NULL, NULL, '{"auditLogEntry": {"id": 401, "codeChange": {"after": "abc"}, "channelChange": {"after": {"id": 0}}, "inviterChange": {"after": {"id": 0}}, "target": {"max_age": 0}}}'),
            (1101, 110, NULL, NULL, '{"auditLogEntry": {"id": 1101, "name": {"after": "obcy"}, "archived": {"after": false}, "target": {"id": 9, "type": 0}}}'),
            (400, 40, NULL, NULL, '{"error": "Serialization failed", "message": "...", "eventType": "GuildAuditLogCreated"}'),
            (600, 60, 9, '[{"key": "name", "new_value": "nowa"}]', '{"auditLogEntry": {"id": 600, "nameChange": {"after": "inna"}, "target": {"id": 8}}}'),
            (620, 62, NULL, NULL, NULL),
            (720, 72, NULL, NULL, 'not json')
        ) AS v(id, action_type, target, changes, raw);

        INSERT INTO poll_events (id, message_discord_id, channel_discord_id, guild_discord_id, user_discord_id,
            answer_id, event_type, event_timestamp_utc, received_at_utc, raw_event_json)
        SELECT gen_random_uuid(), v.message, v.channel, 1, v.voter, v.answer, 0, now(), now(), v.raw
        FROM (VALUES
            (21::bigint, 31::bigint, 1, 0, '{"pollVoteUpdate": {"user_id": 1, "answer_id": 2, "channel_id": 31, "message_id": 21}}'),
            (0, 0, 2, 0, '{"pollVoteUpdate": {"user_id": 2, "answer_id": 4, "channel_id": 32, "message_id": 22}}'),
            (0, 0, 3, 0, '{"error": "Serialization failed"}'),
            (23, 33, 4, 1, '{"pollVoteUpdate": {"user_id": 4, "answer_id": 3, "channel_id": 34, "message_id": 24}}'),
            (24, 34, 5, 0, NULL)
        ) AS v(message, channel, voter, answer, raw);
        """;

    [Fact]
    public async Task Up_FillsWhatTheOldTextHolds_AndNothingElse()
    {
        var connectionString = await PostgresFixture.CreateDatabaseAsync();
        await using var db = new DiscordDbContext(new DbContextOptionsBuilder<DiscordDbContext>()
            .UseNpgsql(connectionString).UseSnakeCaseNamingConvention().Options);
        var migrations = db.Database.GetMigrations().ToList();
        var index = migrations.FindIndex(m => m.EndsWith("_RepairOldAuditAndPollRows", StringComparison.Ordinal));
        await db.GetService<IMigrator>().MigrateAsync(migrations[index - 1]);
        await db.Database.ExecuteSqlRawAsync(SeedSql.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal));

        const string OtherAuditColumns = """
            SELECT string_agg((to_jsonb(a) - 'target_discord_id' - 'changes_json' - 'options_json')::text, E'\n' ORDER BY id) FROM audit_log_events AS a
            """;
        const string OtherPollColumns = """
            SELECT string_agg((to_jsonb(p) - 'answer_id' - 'message_discord_id' - 'channel_discord_id')::text, E'\n' ORDER BY id) FROM poll_events AS p
            """;
        var othersBefore = (await ReadTextAsync(OtherAuditColumns), await ReadTextAsync(OtherPollColumns));

        await db.GetService<IMigrator>().MigrateAsync(migrations[index]);

        Assert.Equal(othersBefore, (await ReadTextAsync(OtherAuditColumns), await ReadTextAsync(OtherPollColumns)));
        await AssertRowsAsync("""
            SELECT jsonb_object_agg(audit_log_discord_id, jsonb_build_array(target_discord_id::text, options_json, changes_json)) FROM audit_log_events
            """, """
            {
              "11": ["1585450909591142400", null, null],
              "13": ["1585450909591142400", {"id": "1500588551493128374", "type": "1"}, null],
              "14": ["1585450909591142400", {"id": "1500588551493128374", "type": "0"}, null],
              "24": ["7", null, [{"key": "nick", "new_value": "nick"}]],
              "26": [null, {"channel_id": "1585450909591142400", "count": "2"}, null],
              "27": [null, {"count": "1"}, null],
              "40": [null, null, [{"key": "code", "new_value": "yJtaXwR"}, {"key": "channel_id", "new_value": "1585450909591142400"},
                {"key": "inviter_id", "new_value": "1509294271243485275"}, {"key": "temporary", "new_value": false}]],
              "60": ["1585450951852957878", null, [{"key": "name", "new_value": "emotka"}]],
              "62": ["1585450951852957878", null, [{"key": "name", "old_value": "emotka"}]],
              "241": ["7", null, [{"key": "nick", "old_value": "stary", "new_value": "nowy"}]],
              "242": ["7", null, [{"key": "nick", "old_value": "stary"}]],
              "243": ["7", null, null],
              "141": ["1585450909591142400", null, null],
              "401": [null, null, [{"key": "code", "new_value": "abc"}]],
              "1101": ["9", null, [{"key": "name", "new_value": "obcy"}, {"key": "archived", "new_value": false}]],
              "72": [null, {"channel_id": "1585450909591142400", "count": "1"}, null],
              "110": ["1585450949642559541", null, [{"key": "name", "new_value": "wątek"}, {"key": "type", "new_value": 11},
                {"key": "parent_id", "new_value": "1585450908047904850"}, {"key": "archived", "new_value": false},
                {"key": "locked", "new_value": false}, {"key": "auto_archive_duration", "new_value": 4320}]],
              "400": [null, null, null],
              "600": ["9", null, [{"key": "name", "new_value": "nowa"}]],
              "620": [null, null, null],
              "720": [null, null, null]
            }
            """);
        await AssertRowsAsync("""
            SELECT jsonb_object_agg(user_discord_id, jsonb_build_array(message_discord_id, channel_discord_id, answer_id)) FROM poll_events
            """, """{"1": [21, 31, 2], "2": [22, 32, 4], "3": [0, 0, 0], "4": [23, 33, 1], "5": [24, 34, 0]}""");

        async Task AssertRowsAsync(string sql, string expected)
        {
            var actual = JsonNode.Parse(await ReadTextAsync(sql));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), actual!.ToJsonString());
        }

        async Task<string> ReadTextAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            return (string)(await command.ExecuteScalarAsync())!;
        }
    }
}
