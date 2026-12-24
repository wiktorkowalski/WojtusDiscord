using DiscordEventService.Data;
using DiscordEventService.Jobs;
using DSharpPlus.Entities;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using Xunit;

namespace DiscordEventService.Tests;

// A message that was stored before the type, stickers, poll and forward had a column gets them from a later
// backfill, and the backfill changes nothing else on the row.
public sealed class MessagesBackfillDetailsTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string SeedSql = """
        INSERT INTO guilds (id, discord_id, name, owner_id, first_seen_utc, last_updated_utc)
        VALUES ('00000000-0000-0000-0000-000000000001', 1, 'g', 0, now(), now());

        INSERT INTO channels (id, discord_id, guild_id, name, type, position, is_nsfw, is_deleted, first_seen_utc, last_updated_utc)
        VALUES ('00000000-0000-0000-0000-000000000002', 2, '00000000-0000-0000-0000-000000000001', 'general', 0, 0, false, false, now(), now());

        INSERT INTO users (id, discord_id, username, is_bot, is_system, first_seen_utc, last_updated_utc)
        VALUES ('00000000-0000-0000-0000-000000000003', 3, 'u', false, false, now(), now());

        INSERT INTO messages (discord_id, channel_id, guild_id, author_id, content, type, created_at_utc, flags,
            has_attachments, has_embeds, is_deleted, first_seen_utc, last_updated_utc)
        SELECT v.discord_id, '00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000001',
            '00000000-0000-0000-0000-000000000003', 'stara treść', v.type, '2023-05-01', 0, false, false, false, '2024-01-01', '2024-01-01'
        FROM (VALUES (100, NULL), (101, 19)) AS v(discord_id, type);
        """;

    public async Task InitializeAsync()
    {
        await using var db = NewContext();
        await db.Messages.ExecuteDeleteAsync();
        await db.Guilds.ExecuteDeleteAsync();
        await db.Users.ExecuteDeleteAsync();
        await db.Database.ExecuteSqlRawAsync(SeedSql);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task FillMissingDetails_RowWithoutAType_GetsTheFourColumnsOnly()
    {
        var before = await OtherColumnsAsync(100);
        await using var db = NewContext();

        Assert.True(await MessagesBackfillJob.FillMissingDetailsAsync(db, Message(100), CancellationToken.None));

        var row = await db.Messages.SingleAsync(m => m.DiscordId == 100);
        Assert.Equal(0, row.Type);
        Assert.Contains("naklejka", row.StickersJson);
        Assert.Contains("Gramy?", row.PollJson);
        Assert.Contains("oryginał", row.ForwardJson);
        Assert.Equal(before, await OtherColumnsAsync(100));
    }

    [Fact]
    public async Task FillMissingDetails_RowWithAType_StaysAsItIs()
    {
        await using var db = NewContext();

        Assert.False(await MessagesBackfillJob.FillMissingDetailsAsync(db, Message(101), CancellationToken.None));

        var row = await db.Messages.SingleAsync(m => m.DiscordId == 101);
        Assert.Equal((19, null, null, null), (row.Type, row.StickersJson, row.PollJson, row.ForwardJson));
    }

    private async Task<string> OtherColumnsAsync(long id)
    {
        await using var db = NewContext();
        return await db.Database.SqlQuery<string>($"""
            SELECT (to_jsonb(m) - 'type' - 'stickers_json' - 'poll_json' - 'forward_json')::text AS "Value" FROM messages AS m WHERE discord_id = {id}
            """).SingleAsync();
    }

    // The text, the attachments and the edit time differ from the stored row on purpose.
    private static DiscordMessage Message(ulong id) => JsonConvert.DeserializeObject<DiscordMessage>($$$"""
        {"id":"{{{id}}}","channel_id":"2","type":0,"content":"nowa treść","flags":4,"author":{"id":"3","username":"nowy"},
         "timestamp":"2023-05-01T00:00:00+00:00","edited_timestamp":"2026-05-01T00:00:00+00:00",
         "attachments":[{"id":"61","filename":"a.png","size":12,"url":"https://cdn.example/a.png"}],"embeds":[],
         "sticker_items":[{"id":"51","name":"naklejka","format_type":1}],
         "poll":{"question":{"text":"Gramy?"},"allow_multiselect":false,"layout_type":1,"expiry":null,"answers":[{"answer_id":1,"poll_media":{"text":"tak"}}]},
         "message_snapshots":[{"message":{"type":0,"content":"oryginał","timestamp":"2026-05-01T10:00:00+00:00","embeds":[],"attachments":[]}}]}
        """)!;

    private DiscordDbContext NewContext() => new(new DbContextOptionsBuilder<DiscordDbContext>()
        .UseNpgsql(fixture.ConnectionString).UseSnakeCaseNamingConvention().Options);
}
