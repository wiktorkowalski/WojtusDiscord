using DiscordEventService.Services;
using Xunit;

namespace DiscordEventService.Tests;

public sealed class GatewayGapTrackerTests
{
    private static readonly DateTime Start = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private readonly GatewayGapTracker _gaps = new();

    [Fact]
    public void SyncStart_IsTheLastConnectedTickBeforeTheGap()
    {
        _gaps.FinishBoot();
        Tick(0, true);
        Tick(5, true);
        Tick(10, false);
        Tick(15, false);
        Assert.Equal(Start.AddSeconds(5), SyncStartAt(16));
        Assert.Equal(new GatewayGap(Start.AddSeconds(5), Start.AddSeconds(20)), Tick(20, true));
        Assert.Null(Tick(25, true));

        // The first tick after the reconnect can come before the guild does.
        Assert.Equal(Start.AddSeconds(5), SyncStartAt(26));
    }

    [Fact]
    public void SyncStart_ForgetsAnEarlierGap()
    {
        Tick(0, true);
        Tick(5, false);
        Tick(10, true);
        Tick(3600, true);
        Assert.Null(SyncStartAt(3601));

        Tick(3605, false);
        Assert.Equal(Start.AddSeconds(3600), SyncStartAt(3606));
    }

    [Fact]
    public void SyncStart_KeepsTheFirstGapWhenTheSessionDropsAgain()
    {
        _gaps.FinishBoot();
        Tick(0, true);
        Tick(5, false);
        Tick(480, true);
        Tick(485, false);

        // The row covers only the second gap: between the two the bot was connected.
        Assert.Equal(new GatewayGap(Start.AddSeconds(480), Start.AddSeconds(540)), Tick(540, true));
        Assert.Equal(Start, SyncStartAt(541));
    }

    [Fact]
    public void SyncStart_IsNullBeforeTheFirstConnect()
    {
        Assert.Null(SyncStartAt(0));
        Tick(0, false);
        Assert.Null(SyncStartAt(1));
        Assert.Null(Tick(5, true));
    }

    [Fact]
    public void Observe_ReportsNoGapBeforeTheBootIsFinished()
    {
        Tick(0, true);
        Tick(5, false);

        Assert.Null(Tick(10, true));
        Assert.Equal(Start, SyncStartAt(11));
    }

    private GatewayGap? Tick(int second, bool isConnected) => _gaps.Observe(Start.AddSeconds(second), isConnected);

    private DateTime? SyncStartAt(int second) => _gaps.SyncStart(Start.AddSeconds(second));
}
