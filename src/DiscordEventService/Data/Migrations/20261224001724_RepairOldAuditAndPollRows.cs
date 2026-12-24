using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiscordEventService.Data.Migrations;

/// <inheritdoc />
public partial class RepairOldAuditAndPollRows : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Until AddChangeHistory the audit rows were written without the target, the options and the changes. The
        // text of DSharpPlus's object is in raw_event_json. Each value goes where Discord puts it (AuditLogFrameParser):
        // the target of a permission overwrite (13, 14) is its channel, and a move (26), a disconnect (27) and
        // an invite (40) get no target. A value that the text does not hold stays out: DSharpPlus gives an
        // empty object for most changes, and always 0 for the type change of an overwrite and for the limits of
        // an invite. Its target of a deleted message (72) is the user who deleted it, not the author.
        migrationBuilder.Sql("""
            WITH old AS (
                SELECT a.id, a.action_type, e.entry
                FROM audit_log_events AS a
                CROSS JOIN LATERAL (SELECT CASE WHEN a.raw_event_json IS JSON OBJECT
                    THEN a.raw_event_json::jsonb->'auditLogEntry' END AS entry) AS e
                WHERE a.target_discord_id IS NULL AND a.changes_json IS NULL AND a.options_json IS NULL
                    AND jsonb_typeof(e.entry) = 'object'),
            repaired AS (
                SELECT id,
                    CASE
                        WHEN action_type IN (11, 24, 60, 62, 110) THEN (entry->'target'->>'id')::bigint
                        WHEN action_type IN (13, 14) THEN (entry->'channel'->>'id')::bigint
                    END AS target,
                    CASE
                        WHEN action_type IN (13, 14) AND entry->'target'->>'id' IS NOT NULL THEN jsonb_build_object(
                            'id', entry->'target'->>'id', 'type', entry->'target'->>'type')
                        WHEN action_type = 26 THEN jsonb_build_object(
                            'channel_id', entry->'channel'->>'id', 'count', entry->>'userCount')
                        WHEN action_type = 27 THEN jsonb_build_object('count', entry->>'userCount')
                        WHEN action_type = 72 THEN jsonb_build_object(
                            'channel_id', entry->'channel'->>'id', 'count', entry->>'messageCount')
                    END AS options,
                    -- Only a change that has a value; without any, null and not an empty list. For an object outside
                    -- its cache DSharpPlus gives 0 as an id and as the type of a thread, which no thread has.
                    nullif(jsonb_path_query_array(jsonb_strip_nulls(CASE action_type
                        WHEN 24 THEN jsonb_build_array(
                            jsonb_build_object('key', 'nick', 'old_value', entry->'nicknameChange'->'before',
                                'new_value', entry->'nicknameChange'->'after'))
                        WHEN 40 THEN jsonb_build_array(
                            jsonb_build_object('key', 'code', 'new_value', entry->'codeChange'->'after'),
                            jsonb_build_object('key', 'channel_id', 'new_value', nullif(entry->'channelChange'->'after'->>'id', '0')),
                            jsonb_build_object('key', 'inviter_id', 'new_value', nullif(entry->'inviterChange'->'after'->>'id', '0')),
                            jsonb_build_object('key', 'temporary', 'new_value', entry->'temporaryChange'->'after'))
                        WHEN 60 THEN jsonb_build_array(
                            jsonb_build_object('key', 'name', 'new_value', entry->'nameChange'->'after'))
                        WHEN 62 THEN jsonb_build_array(
                            jsonb_build_object('key', 'name', 'old_value', entry->'nameChange'->'before'))
                        WHEN 110 THEN jsonb_build_array(
                            jsonb_build_object('key', 'name', 'new_value', entry->'name'->'after'),
                            jsonb_build_object('key', 'type', 'new_value', nullif(entry->'target'->'type', '0'::jsonb)),
                            jsonb_build_object('key', 'parent_id', 'new_value', entry->'target'->>'parent_id'),
                            jsonb_build_object('key', 'archived', 'new_value', entry->'archived'->'after'),
                            jsonb_build_object('key', 'locked', 'new_value', entry->'locked'->'after'),
                            jsonb_build_object('key', 'auto_archive_duration',
                                'new_value', entry->'target'->'thread_metadata'->'auto_archive_duration'))
                    END), '$[*] ? (exists (@.old_value) || exists (@.new_value))'), '[]'::jsonb) AS changes
                FROM old)
            UPDATE audit_log_events AS a
            SET target_discord_id = r.target, options_json = r.options, changes_json = r.changes
            FROM repaired AS r
            WHERE a.id = r.id;
            """);

        // The vote handler could not read the answer, and for a poll outside the cache not the message either.
        // Discord numbers the answers from 1.
        migrationBuilder.Sql("""
            WITH old AS (
                SELECT p.id, v.vote
                FROM poll_events AS p
                CROSS JOIN LATERAL (SELECT CASE WHEN p.raw_event_json IS JSON OBJECT
                    THEN p.raw_event_json::jsonb->'pollVoteUpdate' END AS vote) AS v
                WHERE p.answer_id = 0 AND (v.vote->>'answer_id')::int > 0)
            UPDATE poll_events AS p
            SET answer_id = (o.vote->>'answer_id')::int,
                message_discord_id = CASE WHEN p.message_discord_id = 0
                    THEN coalesce((o.vote->>'message_id')::bigint, 0) ELSE p.message_discord_id END,
                channel_discord_id = CASE WHEN p.channel_discord_id = 0
                    THEN coalesce((o.vote->>'channel_id')::bigint, 0) ELSE p.channel_discord_id END
            FROM old AS o
            WHERE p.id = o.id;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Intentionally empty: the filled values are true, and nothing was replaced.
    }
}
