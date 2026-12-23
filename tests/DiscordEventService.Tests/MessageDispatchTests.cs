using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static DiscordEventService.Tests.GatewayHarness;

namespace DiscordEventService.Tests;

public sealed class MessageDispatchTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private GatewayHarness _gateway = null!;

    public async Task InitializeAsync() => _gateway = await StartAsync(fixture.ConnectionString);

    public async Task DisposeAsync() => await _gateway.DisposeAsync();

    [Fact]
    public async Task MessageCreate_StoresTypeAndStickers()
    {
        await _gateway.SendAsync("MESSAGE_CREATE", Message(100, """
            "type":0,"content":"","sticker_items":[{"id":"51","name":"naklejka","format_type":1}]
            """));

        var message = await _gateway.StoredAsync(db => db.Messages.Where(m => m.DiscordId == 100));

        Assert.Equal((0, null, null, null), (message.Type, message.Content, message.PollJson, message.ForwardJson));
        AssertJson("""[{"Id":51,"Name":"naklejka","FormatType":1}]""", message.StickersJson);
    }

    [Fact]
    public async Task MessageCreate_StoresThePoll()
    {
        await _gateway.SendAsync("MESSAGE_CREATE", Message(101, """
            "type":0,"content":"","poll":{"question":{"text":"Gramy?"},"allow_multiselect":true,"layout_type":1,"expiry":"2026-12-24T10:00:00+00:00",
              "answers":[{"answer_id":1,"poll_media":{"text":"tak","emoji":{"id":null,"name":"👍"}}},
                         {"answer_id":2,"poll_media":{"text":"nie","emoji":{"id":"41","name":"wojak"}}}]}
            """));

        var message = await _gateway.StoredAsync(db => db.Messages.Where(m => m.DiscordId == 101));

        AssertJson("""
            {"Question":"Gramy?","ExpiresAtUtc":"2026-12-24T10:00:00Z","AllowMultiselect":true,
             "Answers":[{"Id":1,"Text":"tak","EmojiId":null,"EmojiName":"👍"},{"Id":2,"Text":"nie","EmojiId":41,"EmojiName":"wojak"}]}
            """, message.PollJson);
    }

    [Fact]
    public async Task MessageCreate_StoresWhatAForwardShows()
    {
        await _gateway.SendAsync("MESSAGE_CREATE", Message(102, $$$"""
            "type":0,"content":"","message_reference":{"type":1,"guild_id":"{{{GuildId}}}","channel_id":"{{{VoiceChannelId}}}","message_id":"90"},
            "message_snapshots":[{"message":{"type":0,"content":"oryginał","timestamp":"2026-05-01T10:00:00+00:00","embeds":[],"mentions":[],"mention_roles":[],
              "attachments":[{"id":"61","filename":"a.png","size":12,"url":"https://cdn.example/a.png"}]}}]
            """));

        var message = await _gateway.StoredAsync(db => db.Messages.Where(m => m.DiscordId == 102));

        AssertJson($$"""
            [{"GuildId":{{GuildId}},"ChannelId":{{VoiceChannelId}},"MessageId":90,"Content":"oryginał","SentAtUtc":"2026-05-01T10:00:00Z",
              "Attachments":[{"Id":61,"Url":"https://cdn.example/a.png","FileName":"a.png","FileSize":12}],"Embeds":[],"Stickers":[]}]
            """, message.ForwardJson);
        Assert.Null(message.ReplyToDiscordId);
    }

    [Fact]
    public async Task MessageCreate_ReplyToADeletedMessage_KeepsItsId()
    {
        await _gateway.SendAsync("MESSAGE_CREATE", Message(103, $$"""
            "type":19,"content":"odpowiedź","referenced_message":null,
            "message_reference":{"type":0,"guild_id":"{{GuildId}}","channel_id":"{{TextChannelId}}","message_id":"91"}
            """));

        var message = await _gateway.StoredAsync(db => db.Messages.Where(m => m.DiscordId == 103));

        Assert.Equal((19, 91UL), (message.Type, message.ReplyToDiscordId));
    }

    [Fact]
    public async Task MessageUpdate_FillsInWhatAnOlderRowLacks()
    {
        const string Sticker = """
            "type":0,"content":"cześć","sticker_items":[{"id":"51","name":"naklejka","format_type":1}]
            """;
        await _gateway.SendAsync("MESSAGE_CREATE", Message(104, Sticker));
        await _gateway.StoredAsync(db => db.Messages.Where(m => m.DiscordId == 104));
        await using (var db = _gateway.NewContext())
            await db.Messages.Where(m => m.DiscordId == 104)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Type, (int?)null).SetProperty(m => m.StickersJson, (string?)null));

        await _gateway.SendAsync("MESSAGE_UPDATE", Message(104, Sticker));

        var message = await _gateway.StoredAsync(db => db.Messages.Where(m => m.DiscordId == 104 && m.Type != null));
        Assert.NotNull(message.StickersJson);
    }

    private static string Message(ulong id, string fields) => $$"""
        {"id":"{{id}}","channel_id":"{{TextChannelId}}","guild_id":"{{GuildId}}","timestamp":"2026-12-23T10:00:00+00:00","edited_timestamp":null,
         "author":{"id":"{{MemberId}}","username":"ola","discriminator":"0"},"member":{"roles":[],"joined_at":"2026-01-02T00:00:00Z"},
         "mentions":[],"mention_roles":[],"mention_everyone":false,"attachments":[],"embeds":[],"pinned":false,"tts":false,"flags":0,{{fields}}}
        """;

    private static void AssertJson(string expected, string? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual ?? "null")), actual);
}
