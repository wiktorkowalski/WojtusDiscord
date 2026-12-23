using DiscordEventService.Services;
using Xunit;

namespace DiscordEventService.Tests;

public sealed class GatewayGapTrackerTests
{
    private static readonly DateTime Start = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private readonly GatewayGapTracker _gaps = new();

    [Fact]
    public void CurrentGapStart_IsTheLastConnectedTickBeforeTheGap()
    {
        Tick(0, true);
        Tick(5, true);
        Tick(10, false);
        Tick(15, false);
        Assert.Equal(Start.AddSeconds(5), GapStartAt(16));

        // The first tick after the reconnect can come before the guild does.
        Tick(20, true);
        Assert.Equal(Start.AddSeconds(5), GapStartAt(21));
    }

    [Fact]
    public void CurrentGapStart_ForgetsAnEarlierGap()
    {
        Tick(0, true);
        Tick(5, false);
        Tick(10, true);
        Tick(3600, true);
        Assert.Null(GapStartAt(3601));

        Tick(3605, false);
        Assert.Equal(Start.AddSeconds(3600), GapStartAt(3606));
    }

    [Fact]
    public void CurrentGapStart_IsNullBeforeTheFirstConnect()
    {
        Assert.Null(GapStartAt(0));
        Tick(0, false);
        Assert.Null(GapStartAt(1));
    }

    private void Tick(int second, bool isConnected) => _gaps.Observe(Start.AddSeconds(second), isConnected);

    private DateTime? GapStartAt(int second) => _gaps.CurrentGapStart(Start.AddSeconds(second));
}
