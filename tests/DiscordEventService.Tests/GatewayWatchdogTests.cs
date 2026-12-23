using DiscordEventService.Services;
using Xunit;

namespace DiscordEventService.Tests;

public sealed class GatewayWatchdogTests
{
    private static readonly TimeSpan Boot = TimeSpan.FromSeconds(5);
    private readonly GatewayWatchdog _watchdog = new();

    [Fact]
    public void ShouldRestart_FiresOnceAfterTheLimit()
    {
        Assert.False(_watchdog.ShouldRestart(isConnected: false, Boot));
        Assert.False(_watchdog.ShouldRestart(isConnected: false, Boot + GatewayWatchdog.Limit - TimeSpan.FromSeconds(1)));
        Assert.True(_watchdog.ShouldRestart(isConnected: false, Boot + GatewayWatchdog.Limit));
        Assert.False(_watchdog.ShouldRestart(isConnected: false, Boot + (2 * GatewayWatchdog.Limit)));
    }

    [Fact]
    public void ShouldRestart_StartsOverAfterAReconnect()
    {
        _watchdog.ShouldRestart(isConnected: false, Boot);
        _watchdog.ShouldRestart(isConnected: true, Boot + TimeSpan.FromMinutes(9));

        Assert.False(_watchdog.ShouldRestart(isConnected: false, Boot + TimeSpan.FromMinutes(10)));
        Assert.True(_watchdog.ShouldRestart(isConnected: false, Boot + TimeSpan.FromMinutes(20)));
    }

    [Fact]
    public void ShouldRestart_NeverFiresAfterARejectedToken()
    {
        _watchdog.Disarm();
        _watchdog.ShouldRestart(isConnected: false, Boot);

        Assert.False(_watchdog.ShouldRestart(isConnected: false, Boot + (3 * GatewayWatchdog.Limit)));
    }
}
