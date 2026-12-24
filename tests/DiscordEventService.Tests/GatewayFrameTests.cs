using System.Net.WebSockets;
using System.Text;
using DiscordEventService.Data;
using DiscordEventService.Services.GatewayFrames;
using DSharpPlus.Net.Gateway;
using DSharpPlus.Net.Gateway.Compression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DiscordEventService.Tests;

public sealed class GatewayFrameTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly RecordingLogger _log = new();
    private readonly FrameDetails _details = new(new MemoryCache(new MemoryCacheOptions()), NullLogger<FrameDetails>.Instance);
    private readonly GatewayFrameQueue _queue = new(NullLogger<GatewayFrameQueue>.Instance);

    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        _services = new ServiceCollection()
            .AddDbContext<DiscordDbContext>(o => o.UseNpgsql(fixture.ConnectionString).UseSnakeCaseNamingConvention())
            .BuildServiceProvider();
        using var scope = _services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DiscordDbContext>().GatewayFrames.ExecuteDeleteAsync();
    }

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task ReadAsync_StoresTheTextOfDiscordAndPassesTheFrameOn()
    {
        const string Payload = """{ "guild_id":"1", "burst":true, "new_field":{"a":"\u0000ż"} }""";
        var frame = Dispatch("MESSAGE_REACTION_ADD", Payload, sequence: 7);
        using var transport = new RecordingTransportService(new FakeTransport(frame), _queue, _details);

        var read = await transport.ReadAsync();
        await StoreAllAsync();

        Assert.True(read.TryGetMessage(out var bytes));
        Assert.Same(frame, bytes);
        var stored = Assert.Single(await StoredAsync());
        Assert.Equal(("MESSAGE_REACTION_ADD", 1UL, 7, Payload),
            (stored.EventName, stored.GuildDiscordId, stored.Sequence, stored.PayloadJson));
    }

    // DSharpPlus gets the frame only after this read, so its handler can never be earlier than the values.
    [Fact]
    public async Task ReadAsync_KnowsTheTrackIdAndTheSuperReactionWhenItReturns()
    {
        const string Song = """{"type":2,"name":"Spotify","details":"Piosenka","sync_id":"track1","timestamps":{"start":1766484000123}}""";
        const string Reaction = """{"guild_id":"1","message_id":"5","user_id":"12","burst":true,"emoji":{"id":null,"name":"👍"}}""";
        var start = DateTimeOffset.FromUnixTimeMilliseconds(1766484000123).UtcDateTime;

        await ReadAsync(Dispatch("GUILD_CREATE", $$"""{"id":"1","presences":[{"user":{"id":"12"},"activities":[{{Song}}]}]}"""));
        await ReadAsync(Dispatch("MESSAGE_REACTION_ADD", Reaction));

        Assert.Equal("track1", _details.SpotifyTrackId(start, "Piosenka"));
        Assert.Null(_details.SpotifyTrackId(start, "Inna"));
        Assert.False(_details.TakeBurst(isAdded: false, 5, 12, 0, "👍"));
        Assert.True(_details.TakeBurst(isAdded: true, 5, 12, 0, "👍"));
        Assert.False(_details.TakeBurst(isAdded: true, 5, 12, 0, "👍"));

        async Task ReadAsync(byte[] frame)
        {
            using var transport = new RecordingTransportService(new FakeTransport(frame), _queue, _details);
            await transport.ReadAsync();
        }
    }

    [Theory]
    [InlineData("VOICE_SERVER_UPDATE", """{"token":"secret","guild_id":"1","endpoint":"x"}""")]
    [InlineData("INTERACTION_CREATE", """{"token":"secret","guild_id":"1","type":2}""")]
    public async Task Writer_RemovesTheToken(string eventName, string payload)
    {
        _queue.Add(Dispatch(eventName, payload));
        await StoreAllAsync();

        var stored = Assert.Single(await StoredAsync());
        Assert.DoesNotContain("secret", stored.PayloadJson);
        Assert.Contains("guild_id", stored.PayloadJson);
    }

    [Fact]
    public async Task Writer_SkipsPrivateMessagesLoginsAndHeartbeats()
    {
        _queue.Add(Dispatch("MESSAGE_CREATE", """{"content":"prywatne"}"""));
        _queue.Add(Dispatch("READY", """{"session_id":"abc","guilds":[]}"""));
        _queue.Add(Encoding.UTF8.GetBytes("""{"t":null,"s":null,"op":11,"d":null}"""));
        _queue.Add(Dispatch("GUILD_CREATE", """{"id":"5","name":"x"}"""));
        await StoreAllAsync();

        Assert.Equal(5UL, Assert.Single(await StoredAsync()).GuildDiscordId);
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public async Task Writer_StoresTheWholeAuditLogEntry()
    {
        // 192 is a kind that DSharpPlus does not hand over.
        _queue.Add(Dispatch("GUILD_AUDIT_LOG_ENTRY_CREATE", """
            {"id":"175928847299117063","guild_id":"1","user_id":"11","target_id":"22","action_type":192,"reason":"powód",
             "changes":[{"key":"name","old_value":"a","new_value":"b"}],"options":{"channel_id":"22","status":"gramy"}}
            """));
        await StoreAllAsync();

        using var scope = _services.CreateScope();
        var entry = Assert.Single(await scope.ServiceProvider.GetRequiredService<DiscordDbContext>()
            .AuditLogEvents.AsNoTracking().Where(a => a.AuditLogDiscordId == 175928847299117063).ToListAsync());
        Assert.Equal((1UL, 11UL, 22UL, 192, "powód"),
            (entry.GuildDiscordId, entry.UserDiscordId, entry.TargetDiscordId, entry.ActionType, entry.Reason));
        Assert.Contains("old_value", entry.ChangesJson);
        Assert.Contains("gramy", entry.OptionsJson);
        // The example of Discord's documentation for this id.
        Assert.Equal(new DateTime(2016, 4, 30, 11, 18, 25, 796, DateTimeKind.Utc), entry.EventTimestampUtc);
        Assert.Single(await StoredAsync());
    }

    [Fact]
    public async Task Writer_ABrokenAuditLogEntryStillStoresItsFrame()
    {
        _queue.Add(Dispatch("GUILD_AUDIT_LOG_ENTRY_CREATE", """{"guild_id":"1"}"""));
        await StoreAllAsync();

        Assert.Single(await StoredAsync());
        Assert.Single(_log.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Writer_ABadFrameDoesNotCostTheOthers()
    {
        _queue.Add(Dispatch("TYPING_START", """{"guild_id":"1"}"""));
        _queue.Add("not json"u8.ToArray());
        // Longer than the column: Postgres rejects this row with SQLSTATE 22001.
        _queue.Add(Dispatch(new string('X', 101), """{"guild_id":"1"}"""));
        _queue.Add(Dispatch("TYPING_START", """{"guild_id":"1"}"""));
        await StoreAllAsync();

        Assert.Equal(2, (await StoredAsync()).Count);
        Assert.Equal(2, _log.Entries.Count(e => e.Level == LogLevel.Error));
    }

    [Fact]
    public async Task Writer_StoppedWithoutADatabase_CountsTheFramesItWasStoring()
    {
        await using var services = new ServiceCollection()
            .AddDbContext<DiscordDbContext>(o => o.UseNpgsql("Host=127.0.0.1;Port=1;Username=x;Database=x"))
            .BuildServiceProvider();
        using var writer = new GatewayFrameWriter(
            _queue, services.GetRequiredService<IServiceScopeFactory>(), _log.For<GatewayFrameWriter>());
        _queue.Add(Dispatch("TYPING_START", """{"guild_id":"1"}"""));

        await writer.StartAsync(CancellationToken.None);
        for (var i = 0; i < 200 && _log.Entries.Count == 0; i++)
            await Task.Delay(50);
        await writer.StopAsync(new CancellationToken(canceled: true));

        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("Stopped with 1 gateway frames"));
    }

    // Fails when a DSharpPlus bump changes how it registers its transport.
    [Fact]
    public void AddDiscordClient_ReadsThroughTheRecorder()
    {
        var client = LogEventCounterTests.BuildClient();

        Assert.IsType<RecordingTransportService>(client.ServiceProvider.GetRequiredService<ITransportService>());
    }

    private static byte[] Dispatch(string eventName, string payload, int sequence = 1) =>
        Encoding.UTF8.GetBytes($$"""{"t":"{{eventName}}","s":{{sequence}},"op":0,"d":{{payload}}}""");

    // Stop, not a wait: it also proves that a deploy stores what is still in the queue.
    private async Task StoreAllAsync()
    {
        using var writer = new GatewayFrameWriter(
            _queue, _services.GetRequiredService<IServiceScopeFactory>(), _log.For<GatewayFrameWriter>());
        await writer.StartAsync(CancellationToken.None);
        await writer.StopAsync(CancellationToken.None);
    }

    private async Task<List<Data.Entities.Events.GatewayFrameEntity>> StoredAsync()
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DiscordDbContext>().GatewayFrames.AsNoTracking().ToListAsync();
    }

    private sealed class FakeTransport(byte[] frame) : ITransportService
    {
        public ValueTask<TransportFrame> ReadAsync() => new(new TransportFrame(frame, WebSocketMessageType.Text));
        public void Initialize(string loggerName, IPayloadDecompressor decompressor) { }
        public ValueTask ConnectAsync(string url) => ValueTask.CompletedTask;
        public ValueTask WriteAsync(ReadOnlyMemory<byte> payload, WebSocketMessageType messageType) => ValueTask.CompletedTask;
        public ValueTask DisconnectAsync(WebSocketCloseStatus closeStatus) => ValueTask.CompletedTask;
        public void Dispose() { }
    }
}
