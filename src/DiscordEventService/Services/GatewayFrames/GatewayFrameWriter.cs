using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Events;
using Npgsql;

namespace DiscordEventService.Services.GatewayFrames;

internal sealed class GatewayFrameWriter(
    GatewayFrameQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<GatewayFrameWriter> logger) : BackgroundService
{
    private const int MaxBatchSize = 200;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    // Docker kills the container 10 s after the stop signal, and the loss line must be logged before that.
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    private volatile int _inFlight;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // No token here: StopAsync completes the queue, and the frames still in it are written first.
        while (await queue.Reader.WaitToReadAsync(CancellationToken.None))
        {
            var batch = new List<object>();
            while (batch.Count < MaxBatchSize && queue.Reader.TryRead(out var frame))
            {
                if (Parse(frame) is not { } entity)
                    continue;

                batch.Add(entity);
                if (ParseAuditLog(entity) is { } auditLogEvent)
                    batch.Add(auditLogEvent);
            }

            if (batch.Count == 0)
                continue;

            _inFlight = batch.Count;
            await StoreAsync(batch, stoppingToken);
            _inFlight = 0;
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        queue.Complete();
        using var drain = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        drain.CancelAfter(DrainTimeout);
        try
        {
            if (ExecuteTask is { } running)
                await running.WaitAsync(drain.Token);
        }
        catch (OperationCanceledException)
        {
            logger.LogError("Stopped with {FrameCount} gateway frames not stored", queue.Reader.Count + _inFlight);
        }

        await base.StopAsync(cancellationToken);
    }

    private GatewayFrameEntity? Parse(ReceivedFrame frame)
    {
        try
        {
            return GatewayFrameParser.Parse(frame);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot read a gateway frame of {SizeBytes} bytes; it is not stored", frame.Bytes.Length);
            return null;
        }
    }

    // The frame itself is stored even when this fails.
    private AuditLogEventEntity? ParseAuditLog(GatewayFrameEntity frame)
    {
        try
        {
            return AuditLogFrameParser.Parse(frame);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot read an audit log entry; it is only in gateway_frames");
            return null;
        }
    }

    private async Task StoreAsync(IReadOnlyList<object> batch, CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DiscordDbContext>();
                db.AddRange(batch);
                await db.SaveChangesAsync(CancellationToken.None);
                return;
            }
            catch (Exception ex) when (IsRejectedValue(ex))
            {
                if (batch.Count == 1)
                {
                    logger.LogError(ex, "Postgres rejects a row of a {EventName} gateway frame; it is not stored",
                        batch[0] is GatewayFrameEntity rejected ? rejected.EventName : batch[0].GetType().Name);
                    return;
                }

                // One bad frame must not cost the others.
                foreach (var frame in batch)
                    await StoreAsync([frame], stoppingToken);
                return;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Storing {FrameCount} gateway frames failed; retrying in {DelaySeconds}s", batch.Count, RetryDelay.TotalSeconds);
                await Task.Delay(RetryDelay, CancellationToken.None);
            }
        }
    }

    // SQLSTATE class 22 = data exception: the same value fails again on every retry.
    private static bool IsRejectedValue(Exception? ex) =>
        ex is not null && (ex is PostgresException { SqlState: ['2', '2', ..] } || IsRejectedValue(ex.InnerException));
}
