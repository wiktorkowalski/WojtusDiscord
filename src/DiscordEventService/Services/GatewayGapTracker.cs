namespace DiscordEventService.Services;

// When the gateway was last down inside this process. DSharpPlus tells it by no event: SocketClosed is
// never dispatched, and GuildDownloadCompleted comes once per process, not once per connect.
internal sealed class GatewayGapTracker
{
    // A gap that ended longer ago belongs to an earlier reconnect.
    private static readonly TimeSpan RecentGap = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private DateTime? _lastConnectedUtc;
    private DateTime? _lastDisconnectedUtc;
    private DateTime? _gapStartUtc;
    private volatile bool _isBootFinished;

    public bool IsBootFinished => _isBootFinished;

    public void FinishBoot() => _isBootFinished = true;

    public void Observe(DateTime nowUtc, bool isConnected)
    {
        lock (_gate)
        {
            if (isConnected)
            {
                _lastConnectedUtc = nowUtc;
                return;
            }

            // The first tick of a gap: the last connected tick is newer than the last disconnected one.
            if (_lastDisconnectedUtc is null || _lastConnectedUtc > _lastDisconnectedUtc)
                _gapStartUtc = _lastConnectedUtc;
            _lastDisconnectedUtc = nowUtc;
        }
    }

    // Null = the reconnect was too quick for a heartbeat tick to see it.
    public DateTime? CurrentGapStart(DateTime nowUtc)
    {
        lock (_gate)
            return nowUtc - _lastDisconnectedUtc <= RecentGap ? _gapStartUtc : null;
    }
}
