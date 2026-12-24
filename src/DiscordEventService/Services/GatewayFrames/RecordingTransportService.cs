using System.Net.WebSockets;
using DSharpPlus.Net.Gateway;
using DSharpPlus.Net.Gateway.Compression;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DiscordEventService.Services.GatewayFrames;

// raw_event_logs holds serialized DSharpPlus objects, so what the library drops is gone. This is the last
// place that still sees Discord's own text.
internal sealed class RecordingTransportService(ITransportService inner, GatewayFrameQueue queue, FrameDetails details) : ITransportService
{
    // DSharpPlus's own implementation is internal, so its type comes from the registration it made.
    public static void Decorate(IServiceCollection services, GatewayFrameQueue queue, FrameDetails details)
    {
        var implementation = services.LastOrDefault(d => d.ServiceType == typeof(ITransportService))?.ImplementationType
            ?? throw new InvalidOperationException("DSharpPlus registers no ITransportService type to record from");

        services.Replace(ServiceDescriptor.Transient<ITransportService>(sp => new RecordingTransportService(
            (ITransportService)ActivatorUtilities.CreateInstance(sp, implementation), queue, details)));
    }

    public async ValueTask<TransportFrame> ReadAsync()
    {
        var frame = await inner.ReadAsync();
        if (frame.TryGetMessage(out var bytes))
        {
            details.Record(bytes);
            queue.Add(bytes);
        }

        return frame;
    }

    public void Initialize(string loggerName, IPayloadDecompressor decompressor) => inner.Initialize(loggerName, decompressor);

    public ValueTask ConnectAsync(string url) => inner.ConnectAsync(url);

    public ValueTask WriteAsync(ReadOnlyMemory<byte> payload, WebSocketMessageType messageType) => inner.WriteAsync(payload, messageType);

    public ValueTask DisconnectAsync(WebSocketCloseStatus closeStatus) => inner.DisconnectAsync(closeStatus);

    public void Dispose() => inner.Dispose();
}
