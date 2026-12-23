using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DiscordEventService.Tests;

// #350: which timestamp a reconnect backfill sizes itself from. A deploy that recreates
// Postgres kills the DB before the bot, so StopAsync cannot write its shutdown row — and the
// resolution used to reach back to whatever row was closed last, however old, turning every
// deploy into a 2-day crawl.
public sealed class DowntimeGapResolutionTests(PostgresFixture fixture)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly List<DiscordDbContext> _contexts = [];
    private DiscordDbContext _db = null!;

    public async Task InitializeAsync()
    {
        _db = NewContext();
        await _db.Database.MigrateAsync();
        await _db.BotDowntimeIntervals.ExecuteDeleteAsync();
        await _db.BotHeartbeats.ExecuteDeleteAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (var context in _contexts)
            await context.DisposeAsync();
    }

    [Fact]
    public async Task ResolveGapStartAsync_IgnoresAClosedRowFromAnEarlierProcess()
    {
        // The prod signature: a 33-day-old closed row, no row for this boot, and heartbeats
        // that stopped 22s before it. The gap is 22s, not 33 days.
        var boot = DateTime.UtcNow;
        var lastHeartbeat = boot.AddSeconds(-22);
        await AddClosedIntervalAsync(startedAt: boot.AddDays(-33).AddMinutes(-5), endedAt: boot.AddDays(-33));
        await AddHeartbeatAsync(lastHeartbeat);

        var resolved = await NewTracker().ResolveGapStartAsync(boot);

        Assert.NotNull(resolved);
        Assert.Equal(lastHeartbeat, resolved!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task ResolveGapStartAsync_PrefersARowClosedJustAfterBootOverHeartbeats()
    {
        // The boundary case. A shutdown row is closed from StartAsync, milliseconds after
        // boot — it must still win over the heartbeat fallback, or a legitimate row gets
        // dropped and the bug returns intermittently.
        var boot = DateTime.UtcNow;
        var shutdownStartedAt = boot.AddMinutes(-3);
        await AddClosedIntervalAsync(startedAt: shutdownStartedAt, endedAt: boot.AddMilliseconds(40));
        await AddHeartbeatAsync(boot.AddSeconds(-5));

        var resolved = await NewTracker().ResolveGapStartAsync(boot);

        Assert.Equal(shutdownStartedAt, resolved!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task ResolveGapStartAsync_IgnoresSignalsWrittenAfterBoot()
    {
        // Post-reconnect pollution: by the time this runs the gateway is back, so fresh
        // heartbeats exist. Counting them would report a seconds-long gap however long the
        // bot was actually down.
        var boot = DateTime.UtcNow;
        var lastPreBootHeartbeat = boot.AddHours(-6);
        await AddHeartbeatAsync(lastPreBootHeartbeat);
        await AddHeartbeatAsync(boot.AddSeconds(3));
        await AddHeartbeatAsync(boot.AddSeconds(8));

        var resolved = await NewTracker().ResolveGapStartAsync(boot);

        Assert.Equal(lastPreBootHeartbeat, resolved!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task ResolveGapStartAsync_ReturnsNullOnTheVeryFirstRun()
    {
        Assert.Null(await NewTracker().ResolveGapStartAsync(DateTime.UtcNow));
    }

    [Fact]
    public async Task ResolveGapStartAsync_ReachesBackOverRestartsThatNeverConnected()
    {
        // One Discord outage, two processes that never connected: the backfill must cover all of it,
        // not only the row of the last process.
        var boot = DateTime.UtcNow;
        var lastConnected = boot.AddMinutes(-25);
        await AddHeartbeatAsync(lastConnected);
        await AddClosedIntervalAsync(startedAt: lastConnected, endedAt: boot.AddMinutes(-12));
        await AddClosedIntervalAsync(startedAt: boot.AddMinutes(-12), endedAt: boot.AddMilliseconds(40));

        var resolved = await NewTracker().ResolveGapStartAsync(boot);

        Assert.Equal(lastConnected, resolved!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task ResolveGapStartAsync_KeepsTheStartOfAGapThatOpenedAfterBoot()
    {
        var boot = DateTime.UtcNow.AddHours(-3);
        var droppedAt = boot.AddHours(2);
        await AddHeartbeatAsync(boot.AddSeconds(-5));
        await AddClosedIntervalAsync(startedAt: droppedAt, endedAt: droppedAt.AddMinutes(1));

        var resolved = await NewTracker().ResolveGapStartAsync(boot);

        Assert.Equal(droppedAt, resolved!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task ResolveDeadGatewayStartAsync_ReturnsTheLastConnectedHeartbeat()
    {
        var now = DateTime.UtcNow;
        await AddHeartbeatAsync(now.AddHours(-10));
        await AddHeartbeatAsync(now.AddSeconds(-5), isConnected: false);
        await AddClosedIntervalAsync(startedAt: now.AddDays(-2), endedAt: now.AddDays(-2).AddMinutes(1));

        var start = await NewTracker().ResolveDeadGatewayStartAsync();

        Assert.Equal(now.AddHours(-10), start!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task ResolveDeadGatewayStartAsync_DoesNotOverlapThePreviousRow()
    {
        var now = DateTime.UtcNow;
        await AddHeartbeatAsync(now.AddMinutes(-25));
        await AddClosedIntervalAsync(startedAt: now.AddMinutes(-25), endedAt: now.AddMinutes(-12));

        var start = await NewTracker().ResolveDeadGatewayStartAsync();

        Assert.Equal(now.AddMinutes(-12), start!.Value, TimeSpan.FromMilliseconds(1));
    }

    private async Task AddClosedIntervalAsync(DateTime startedAt, DateTime endedAt)
    {
        _db.BotDowntimeIntervals.Add(new BotDowntimeIntervalEntity
        {
            StartedAtUtc = startedAt,
            EndedAtUtc = endedAt,
            Type = BotDowntimeType.Deploy,
            DetectionMethod = BotDowntimeDetectionMethod.GracefulStop
        });
        await _db.SaveChangesAsync();
    }

    private async Task AddHeartbeatAsync(DateTime atUtc, bool isConnected = true)
    {
        // IsGatewayConnected must be true: GetLastAliveAtUtcAsync excludes anything else, so
        // an in-process gateway drop does not read as "alive".
        _db.BotHeartbeats.Add(new BotHeartbeatEntity { LastHeartbeatUtc = atUtc, IsGatewayConnected = isConnected });
        await _db.SaveChangesAsync();
    }

    // A fresh context per assertion, so the read cannot be served from the tracked graph.
    private DowntimeTrackerService NewTracker() =>
        new(NewContext(), NullLogger<DowntimeTrackerService>.Instance);

    private DiscordDbContext NewContext()
    {
        var context = new DiscordDbContext(new DbContextOptionsBuilder<DiscordDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);
        _contexts.Add(context);
        return context;
    }
}
