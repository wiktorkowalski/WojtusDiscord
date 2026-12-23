using System.Threading.Channels;

namespace DiscordEventService.Services.GatewayFrames;

internal readonly record struct ReceivedFrame(byte[] Bytes, DateTime ReceivedAtUtc);

// Between the gateway read loop and the database. The read loop must never wait for a write:
// a late heartbeat costs the connection.
internal sealed class GatewayFrameQueue(ILogger<GatewayFrameQueue> logger)
{
    // Days of normal traffic. The limit only protects the memory in a long database outage.
    private const int Capacity = 20_000;

    private readonly Channel<ReceivedFrame> _channel = Channel.CreateBounded<ReceivedFrame>(
        new BoundedChannelOptions(Capacity) { SingleReader = true });

    private bool _isFull;

    public ChannelReader<ReceivedFrame> Reader => _channel.Reader;

    public void Add(byte[] bytes)
    {
        if (_channel.Writer.TryWrite(new ReceivedFrame(bytes, DateTime.UtcNow)))
        {
            _isFull = false;
            return;
        }

        // Once per episode: one line per lost frame would flood the log.
        if (!_isFull && !_channel.Reader.Completion.IsCompleted)
            logger.LogError("Gateway frame queue does not accept frames (limit {Capacity}); original payloads are lost until it does", Capacity);
        _isFull = true;
    }

    public void Complete() => _channel.Writer.TryComplete();
}
