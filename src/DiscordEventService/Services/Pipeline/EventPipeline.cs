using System.Diagnostics;
using DiscordEventService.Data;
using DiscordEventService.Infrastructure;

namespace DiscordEventService.Services.Pipeline;

internal sealed class EventPipeline(IServiceScopeFactory scopeFactory, ILoggerFactory loggerFactory)
{
    public async Task ExecuteAsync<TEventArgs>(
        TEventArgs e,
        string eventType,
        string handlerName,
        ulong guildId,
        ulong? channelId,
        ulong? userId,
        Func<EventContext, Task> handler,
        bool logRawEvent = true) where TEventArgs : class
    {
        var logger = loggerFactory.CreateLogger(handlerName);
        var correlationId = Guid.NewGuid();
        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            string? rawJson = null;
            var startedAt = Stopwatch.GetTimestamp();

            // One outcome per event, whatever number of failures it records. Serialization
            // runs before the handler, so a later handler failure overwrites it.
            var outcome = BotMetrics.OutcomeOk;

            async Task RecordFailureAsync(Exception ex) => await RecordHandlerFailureAsync(
                eventType, handlerName, guildId, channelId, userId, rawJson, correlationId, ex);

            // A soft failure does not throw (FkResolver records it and the handler returns),
            // so the flag is the only way the outcome below learns of it.
            async Task RecordSoftFailureAsync(Exception ex)
            {
                outcome = BotMetrics.OutcomeFailed;
                await RecordFailureAsync(ex);
            }

            try
            {
                var receivedAt = DateTime.UtcNow;
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DiscordDbContext>();

                // Some events are already raw-logged by a sibling handler (e.g. GuildUpdated by
                // GuildUpdateEventHandler); pass logRawEvent: false to skip a duplicate row.
                if (logRawEvent)
                {
                    var rawEventService = scope.ServiceProvider.GetRequiredService<RawEventLogService>();
                    var serialized = await rawEventService.SerializeAndLogAsync(
                        e, eventType, guildId, channelId, userId, correlationId: correlationId);
                    rawJson = serialized.Json;

                    // Flush the raw event row before handler logic. Any ChangeTracker.Clear()
                    // in upsert services would silently drop staged raw_event_logs rows otherwise.
                    await db.SaveChangesAsync();

                    // Serialization failure means raw_event_logs holds an unreplayable stub. The
                    // row is flagged (serialization_failed=true); surface it loudly and record a
                    // FailedEvent so it is alertable. The handler still runs — it acts on the live
                    // event args, not the JSON, so structured ingestion is unaffected.
                    if (serialized.Error is not null)
                    {
                        outcome = "serialization_failed";
                        logger.LogError(serialized.Error,
                            "Failed to serialize {EventType} in {HandlerName}; stored a flagged stub in raw_event_logs (payload unrecoverable)",
                            eventType, handlerName);
                        await RecordFailureAsync(serialized.Error);
                    }
                }
                else
                {
                    // The event row and a FailedEvent of this handler still hold the text. The sibling
                    // reports a serialization failure.
                    rawJson = scope.ServiceProvider.GetRequiredService<RawEventLogService>().SerializeEvent(e).Json;
                }

                var context = new EventContext(db, scope.ServiceProvider, correlationId, rawJson, receivedAt, logger, RecordSoftFailureAsync);
                await handler(context);
            }
            catch (Exception ex)
            {
                outcome = BotMetrics.OutcomeFailed;
                logger.LogError(ex, "Error handling {EventType} in {HandlerName}", eventType, handlerName);
                await RecordFailureAsync(ex);
            }
            finally
            {
                BotMetrics.EventHandled(eventType, outcome, Stopwatch.GetElapsedTime(startedAt));
            }
        }
    }

    // Isolated scope so a soft failure can be recorded even after the handler's scope faulted.
    private async Task RecordHandlerFailureAsync(
        string eventType,
        string handlerName,
        ulong guildId,
        ulong? channelId,
        ulong? userId,
        string? rawJson,
        Guid correlationId,
        Exception ex)
    {
        using var failureScope = scopeFactory.CreateScope();
        var failedEventService = failureScope.ServiceProvider.GetRequiredService<FailedEventService>();
        await failedEventService.RecordFailureAsync(
            eventType, handlerName, ex,
            guildId, channelId, userId, rawJson, correlationId: correlationId);
    }
}
