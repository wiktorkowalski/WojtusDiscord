using DiscordEventService.Data.Entities.Events;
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
}
