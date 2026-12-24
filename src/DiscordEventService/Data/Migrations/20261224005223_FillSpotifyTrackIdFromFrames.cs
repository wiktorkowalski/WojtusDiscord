using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiscordEventService.Data.Migrations;

/// <inheritdoc />
public partial class FillSpotifyTrackIdFromFrames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // For the songs between AddGatewayFrames and FrameDetails: the id is only in Discord's text. jsonb rejects
        // the escape of a NUL character, and one such frame must not stop the boot.
        migrationBuilder.Sql("""
            WITH frames AS (
                SELECT event_name, CASE WHEN payload_json LIKE '%"sync_id"%' AND payload_json NOT LIKE '%\u0000%'
                    THEN payload_json::jsonb END AS payload
                FROM gateway_frames
                WHERE event_name IN ('PRESENCE_UPDATE', 'GUILD_CREATE')),
            presences AS (
                SELECT payload AS presence FROM frames WHERE event_name = 'PRESENCE_UPDATE'
                UNION ALL
                SELECT jsonb_array_elements(payload->'presences') FROM frames WHERE event_name = 'GUILD_CREATE'),
            tracks AS (
                SELECT DISTINCT ON (user_id, started_at_utc, song)
                    (p.presence->'user'->>'id')::bigint AS user_id,
                    'epoch'::timestamptz + (a.activity->'timestamps'->>'start')::bigint * interval '1 millisecond' AS started_at_utc,
                    left(a.activity->>'details', 256) AS song,
                    left(a.activity->>'sync_id', 256) AS track_id
                FROM presences AS p
                CROSS JOIN LATERAL jsonb_array_elements(p.presence->'activities') AS a(activity)
                WHERE a.activity->>'sync_id' IS NOT NULL
                ORDER BY user_id, started_at_utc, song)
            UPDATE activities AS a
            SET spotify_track_id = t.track_id
            FROM tracks AS t
            JOIN users AS u ON u.discord_id = t.user_id
            WHERE a.user_id = u.id AND a.spotify_track_id IS NULL
                AND a.spotify_song_title = t.song AND a.started_at_utc = t.started_at_utc;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Intentionally empty: the filled values are true, and nothing was replaced.
    }
}
