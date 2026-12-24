using DiscordEventService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace DiscordEventService.Tests;

// All reads and writes are raw SQL: the EF model fits the newest schema only.
public sealed class FillSpotifyTrackIdFromFramesMigrationTests
{
    private const string SeedSql = """
        INSERT INTO users (id, discord_id, username, is_bot, is_system, first_seen_utc, last_updated_utc)
        VALUES ('00000000-0000-0000-0000-000000000003', 12, 'ola', false, false, now(), now());

        INSERT INTO activities (id, user_id, activity_type, name, spotify_song_title, spotify_track_id, started_at_utc, is_active, first_seen_at_utc, last_seen_at_utc, ended_at_utc)
        SELECT gen_random_uuid(), '00000000-0000-0000-0000-000000000003', 2, 'Spotify', v.song, v.track, v.start::timestamptz, false, now(), now(), now()
        FROM (VALUES
            ('zwykła', NULL, '2025-12-23 10:00:00.123+00'),
            ('z logowania', NULL, '2025-12-23 10:00:00.123+00'),
            ('zwykła', 'znany', '2025-12-23 10:00:00.123+00'),
            ('zwykła', NULL, '2025-12-23 11:00:00+00'),
            ('z NUL', NULL, '2025-12-23 10:00:00.123+00')
        ) AS v(song, track, start);

        INSERT INTO gateway_frames (event_name, guild_discord_id, payload_json, received_at_utc)
        VALUES
            ('PRESENCE_UPDATE', 1, '{"user":{"id":"12"},"activities":[{"type":4,"name":"x"},{"type":2,"details":"zwykła","sync_id":"t1","timestamps":{"start":1766484000123}}]}', now()),
            ('PRESENCE_UPDATE', 1, '{"user":{"id":"12"},"activities":[{"type":2,"details":"zwykła","sync_id":"t1","timestamps":{"start":1766484000123}}]}', now()),
            ('PRESENCE_UPDATE', 1, '{"user":{"id":"12"},"activities":[]}', now()),
            ('PRESENCE_UPDATE', 1, '{"user":{"id":"12"},"activities":[{"type":2,"details":"z NUL","state":"\\u0000","sync_id":"t3","timestamps":{"start":1766484000123}}]}', now()),
            ('GUILD_CREATE', 1, '{"id":"1","presences":[{"user":{"id":"12"},"activities":[{"type":2,"details":"z logowania","sync_id":"t2","timestamps":{"start":1766484000123}}]}]}', now()),
            ('MESSAGE_CREATE', 1, '{"content":"\"sync_id\""}', now());
        """;

    [Fact]
    public async Task Up_FillsTheIdOfTheSongThatTheFrameNames()
    {
        var connectionString = await PostgresFixture.CreateDatabaseAsync();
        await using var db = new DiscordDbContext(new DbContextOptionsBuilder<DiscordDbContext>()
            .UseNpgsql(connectionString).UseSnakeCaseNamingConvention().Options);
        var migrations = db.Database.GetMigrations().ToList();
        var index = migrations.FindIndex(m => m.EndsWith("_FillSpotifyTrackIdFromFrames", StringComparison.Ordinal));
        await db.GetService<IMigrator>().MigrateAsync(migrations[index - 1]);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using (var seed = new NpgsqlCommand(SeedSql, connection))
            await seed.ExecuteNonQueryAsync();

        await db.GetService<IMigrator>().MigrateAsync(migrations[index]);

        await using var read = new NpgsqlCommand("""
            SELECT string_agg(spotify_song_title || '@' || to_char(started_at_utc AT TIME ZONE 'UTC', 'HH24') || '=' || coalesce(spotify_track_id, '-'), ', '
                ORDER BY spotify_song_title COLLATE "C", started_at_utc, spotify_track_id) FROM activities
            """, connection);
        Assert.Equal("z NUL@10=-, z logowania@10=t2, zwykła@10=t1, zwykła@10=znany, zwykła@11=-", await read.ExecuteScalarAsync());
    }
}
