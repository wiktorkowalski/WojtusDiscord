namespace DiscordEventService.Services;

// DSharpPlus has dead states that it never leaves (a failed connect at boot, a drop before READY), and a
// second ConnectAsync on the same client starts a second event reader. So a new process is the way out.
internal sealed class GatewayWatchdog
{
    internal static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    private TimeSpan? _disconnectedSince;
    private volatile bool _disarmed;

    // A rejected token stays rejected, so a restart would only loop.
    public void Disarm() => _disarmed = true;

    // uptime is monotonic: a clock step must not end the process. Returns true once per process.
    public bool ShouldRestart(bool isConnected, TimeSpan uptime)
    {
        if (isConnected)
        {
            _disconnectedSince = null;
            return false;
        }

        _disconnectedSince ??= uptime;
        if (_disarmed || uptime - _disconnectedSince.Value < Limit)
            return false;

        _disarmed = true;
        return true;
    }
}
