namespace DiscordEventService.Services;

internal readonly record struct GatewayGap(DateTime StartedAtUtc, DateTime EndedAtUtc);

// When the gateway was last down inside this process. DSharpPlus tells it by no event: SocketClosed is
// never dispatched, and GuildDownloadCompleted comes once per process, not once per connect.
internal sealed class GatewayGapTracker
{
    // A gap that ended longer ago belongs to an earlier reconnect. Long, because in a Discord outage the
    // guild can come minutes after the gateway; too long only makes the backfill window wider.
    private static readonly TimeSpan RecentGap = TimeSpan.FromMinutes(30);

    private readonly Lock _gate = new();
    private DateTime? _lastConnectedUtc;
    private DateTime? _lastDisconnectedUtc;
    private DateTime? _gapStartUtc;
    private DateTime? _syncStartUtc;
    private volatile bool _isBootFinished;

    public bool IsBootFinished => _isBootFinished;

    public void FinishBoot() => _isBootFinished = true;

    // Returns the gap once, on the first connected tick after it.
    public GatewayGap? Observe(DateTime nowUtc, bool isConnected)
    {
        lock (_gate)
        {
            var wasDown = _lastDisconnectedUtc is not null
                && (_lastConnectedUtc is null || _lastConnectedUtc < _lastDisconnectedUtc);
            if (isConnected)
            {
                _lastConnectedUtc = nowUtc;
                // Not before the boot is finished: a newer downtime row would hide the gap from before
                // the boot from ResolveGapStartAsync.
                return wasDown && _isBootFinished && _gapStartUtc is { } start ? new GatewayGap(start, nowUtc) : null;
            }

            if (!wasDown)
            {
                _gapStartUtc = _lastConnectedUtc;
                // The session can drop again before the guild is back, and then the first gap is not synced yet.
                if (_syncStartUtc is null || nowUtc - _lastDisconnectedUtc > RecentGap)
                    _syncStartUtc = _lastConnectedUtc;
            }

            _lastDisconnectedUtc = nowUtc;
            return null;
        }
    }

    // Null = no heartbeat tick saw it. The real gap can be longer than the one here: DSharpPlus says
    // "connected" until it notices the dead socket and gives up the resume, about 2 minutes at most.
    public DateTime? SyncStart(DateTime nowUtc)
    {
        lock (_gate)
            return nowUtc - _lastDisconnectedUtc <= RecentGap ? _syncStartUtc : null;
    }
}
