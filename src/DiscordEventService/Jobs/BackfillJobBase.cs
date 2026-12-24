using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Infrastructure;

namespace DiscordEventService.Jobs;

// Per-item progress helpers shared by every backfill job. The job lifecycle (scope, checkpoint
// get-or-create, status transitions) lives in BackfillJobExecutor; only the mid-loop progress/error
// book-keeping that runs inside a job's work delegate stays here.
internal abstract class BackfillJobBase
{
    protected abstract BackfillType BackfillType { get; }

    protected async Task RecordErrorAsync(DiscordDbContext db, BackfillCheckpointEntity checkpoint, Exception ex, CancellationToken cancellationToken)
    {
        checkpoint.ErrorCount++;
        checkpoint.LastError = $"{ex.GetType().Name}: {ex.Message}";
        checkpoint.LastErrorAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    // Cursor-less jobs only: they restart from item one on every run, so the reset is unconditional (#358).
    // Cursor jobs must not call this — a mid-flight resume keeps accumulating.
    protected static void StartFreshRun(BackfillCheckpointEntity checkpoint, int totalCount)
    {
        checkpoint.TotalCount = totalCount;
        checkpoint.ProcessedCount = 0;
    }

    protected Task SaveProgressAsync(DiscordDbContext db, BackfillCheckpointEntity checkpoint, CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    // Each voice and stage channel has a text chat of its own.
    protected static bool HasMessages(DSharpPlus.Entities.DiscordChannel channel) => channel.Type
        is DSharpPlus.Entities.DiscordChannelType.Text
        or DSharpPlus.Entities.DiscordChannelType.News
        or DSharpPlus.Entities.DiscordChannelType.Voice
        or DSharpPlus.Entities.DiscordChannelType.Stage
        or DSharpPlus.Entities.DiscordChannelType.PublicThread
        or DSharpPlus.Entities.DiscordChannelType.PrivateThread
        or DSharpPlus.Entities.DiscordChannelType.NewsThread;

    // Fetches one REST batch of messages scrolling backwards from beforeId. Returns the
    // batch, or a non-null failure reason when the channel is unreadable (no permission /
    // deleted) and the per-channel loop should stop.
    protected async Task<(List<DSharpPlus.Entities.DiscordMessage>? Messages, string? FailureReason)> FetchMessageBatchAsync(
        DiscordDbContext db,
        DSharpPlus.Entities.DiscordChannel channel,
        BackfillCheckpointEntity checkpoint,
        ulong? beforeId,
        int batchSize,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            var asyncMessages = beforeId.HasValue
                ? channel.GetMessagesBeforeAsync(beforeId.Value, batchSize)
                : channel.GetMessagesAsync(batchSize);

            List<DSharpPlus.Entities.DiscordMessage> messages = [];
            await foreach (var msg in asyncMessages)
                messages.Add(msg);

            return (messages, null);
        }
        catch (DSharpPlus.Exceptions.UnauthorizedException ex)
        {
            logger.LogWarning("No permission to read messages in channel {ChannelId}", channel.Id);
            await RecordErrorAsync(db, checkpoint, ex, cancellationToken);
            return (null, "UnauthorizedException");
        }
        catch (DSharpPlus.Exceptions.NotFoundException ex)
        {
            logger.LogWarning("Channel {ChannelId} not found (may have been deleted)", channel.Id);
            await RecordErrorAsync(db, checkpoint, ex, cancellationToken);
            return (null, "NotFoundException");
        }
    }

    private const int ArchivedThreadPageSize = 100;

    // Threads never appear in GET /guilds/{id}/channels (Discord excludes them), so the backfill
    // jobs must enumerate them explicitly (#283): all active threads guild-wide, plus per-parent
    // archived pages. Private archived threads require ManageThreads — Unauthorized there just
    // means none are visible to the bot, not a failure.
    protected static async Task<List<DSharpPlus.Entities.DiscordThreadChannel>> ListGuildThreadsAsync(
        DSharpPlus.Entities.DiscordGuild guild,
        IReadOnlyList<DSharpPlus.Entities.DiscordChannel> channels,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var threads = new Dictionary<ulong, DSharpPlus.Entities.DiscordThreadChannel>();

        foreach (var thread in (await guild.ListActiveThreadsAsync()).Threads)
            threads[thread.Id] = thread;

        var threadParents = channels
            .Where(c => c.Type is DSharpPlus.Entities.DiscordChannelType.Text
                     or DSharpPlus.Entities.DiscordChannelType.News
                     or DSharpPlus.Entities.DiscordChannelType.GuildForum
                     or DSharpPlus.Entities.DiscordChannelType.GuildMedia)
            .ToList();

        foreach (var parent in threadParents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await CollectArchivedThreadsAsync(
                parent, before => parent.ListPublicArchivedThreadsAsync(before, ArchivedThreadPageSize),
                "public", threads, logger, cancellationToken);
            await CollectArchivedThreadsAsync(
                parent, before => parent.ListPrivateArchivedThreadsAsync(before, ArchivedThreadPageSize),
                "private", threads, logger, cancellationToken);
        }

        return [.. threads.Values];
    }

    private static async Task CollectArchivedThreadsAsync(
        DSharpPlus.Entities.DiscordChannel parent,
        Func<DateTimeOffset?, Task<DSharpPlus.Entities.ThreadQueryResult>> listPage,
        string visibility,
        Dictionary<ulong, DSharpPlus.Entities.DiscordThreadChannel> threads,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            DateTimeOffset? before = null;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var page = await listPage(before);
                foreach (var thread in page.Threads)
                    threads[thread.Id] = thread;

                // Archived listings page backwards by archive timestamp.
                before = page.Threads.Count > 0 ? page.Threads[^1].ThreadMetadata?.ArchiveTimestamp : null;
                if (!page.HasMore || before is null)
                    break;
            }
        }
        catch (DSharpPlus.Exceptions.UnauthorizedException)
        {
            logger.LogDebug("No permission to list {Visibility} archived threads in channel {ChannelId}", visibility, parent.Id);
        }
        catch (DSharpPlus.Exceptions.NotFoundException)
        {
            logger.LogDebug("Channel {ChannelId} not found while listing {Visibility} archived threads", parent.Id, visibility);
        }
    }

    // Drives the per-item resume-cursor loop shared by the history jobs (Messages, Reactions): skip to the
    // channel a genuinely-interrupted run stopped on (CurrentChannelId, reset to null by the executor after a
    // terminal run), then walk the rest, clearing the per-channel batch cursor (LastProcessedId) only AFTER an
    // item finishes — so the resume channel still sees its saved batch cursor on entry.
    // items MUST be in a stable, deterministic order across runs (jobs guarantee this via OrderBy(c => c.Id));
    // otherwise resume would skip the wrong items.
    protected async Task IterateWithCheckpointAsync<T>(
        DiscordDbContext db,
        BackfillCheckpointEntity checkpoint,
        IReadOnlyList<T> items,
        Func<T, ulong> keyOf,
        Func<T, Task> processItem,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var startIndex = 0;
        if (checkpoint.CurrentChannelId is { } resumeId)
        {
            var found = -1;
            for (var i = 0; i < items.Count; i++)
            {
                if (keyOf(items[i]) == resumeId)
                {
                    found = i;
                    break;
                }
            }

            if (found >= 0)
            {
                startIndex = found;
            }
            else
            {
                logger.LogWarning("Backfill resume cursor {ResumeId} not found in {ItemCount} items, restarting from beginning",
                    resumeId, items.Count);
                checkpoint.CurrentChannelId = null;
                checkpoint.LastProcessedId = null;
            }
        }

        for (var i = startIndex; i < items.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var item = items[i];
            checkpoint.CurrentChannelId = keyOf(item);
            await db.SaveChangesAsync(cancellationToken);

            try
            {
                await processItem(item);
                BotMetrics.BackfillItemFinished(BackfillType.ToString(), failed: false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                BotMetrics.BackfillItemFinished(BackfillType.ToString(), failed: true);
                logger.LogWarning(ex, "Backfill failed for item {ItemId}, continuing with next", keyOf(item));
                await RecordErrorAsync(db, checkpoint, ex, cancellationToken);
            }

            // Reset the per-channel batch cursor AFTER the item, so the resume channel saw its saved
            // LastProcessedId on entry and the next channel starts from the newest message.
            checkpoint.LastProcessedId = null;
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
