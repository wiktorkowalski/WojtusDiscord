using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services;
using DSharpPlus;
using DSharpPlus.Entities;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Jobs;

internal sealed class MessagesBackfillJob(
    DiscordClient discordClient,
    BackfillJobExecutor executor,
    ILogger<MessagesBackfillJob> logger) : BackfillJobBase, IBackfillJob
{
    private const int BatchSize = 100;

    private static readonly TimeSpan DelayBetweenBatches = TimeSpan.FromMilliseconds(500);

    protected override BackfillType BackfillType => BackfillType.Messages;

    public Task ExecuteAsync(ulong guildId, CancellationToken cancellationToken)
        => ExecuteAsync(guildId, null, cancellationToken);

    public Task ExecuteAsync(ulong guildId, DateTime? afterTimestampUtc, CancellationToken cancellationToken)
        => executor.RunAsync(BackfillType, guildId, async ctx =>
        {
            var userService = ctx.Services.GetRequiredService<UserService>();

            var guild = await discordClient.GetGuildAsync(guildId);
            var channels = await guild.GetChannelsAsync();
            var guildEntity = await ctx.Db.Guilds.FirstOrDefaultAsync(g => g.DiscordId == guildId, cancellationToken);

            if (guildEntity is null)
                return BackfillOutcome.ShortCircuit($"Guild {guildId} not found in database");

            var threads = await ListGuildThreadsAsync(guild, channels, logger, cancellationToken);

            var textChannels = channels.Concat<DiscordChannel>(threads)
                .Where(c => c.Type is DSharpPlus.Entities.DiscordChannelType.Text
                         or DSharpPlus.Entities.DiscordChannelType.News
                         // Each voice and stage channel has a text chat of its own.
                         or DSharpPlus.Entities.DiscordChannelType.Voice
                         or DSharpPlus.Entities.DiscordChannelType.Stage
                         or DSharpPlus.Entities.DiscordChannelType.PublicThread
                         or DSharpPlus.Entities.DiscordChannelType.PrivateThread
                         or DSharpPlus.Entities.DiscordChannelType.NewsThread)
                .DistinctBy(c => c.Id)
                .OrderBy(c => c.Id)
                .ToList();

            // The per-channel resume-cursor loop (skip-to-resume + per-channel cursor management)
            // lives in BackfillJobBase; only this job's inner per-channel paging body is passed in.
            await IterateWithCheckpointAsync(ctx.Db, ctx.Checkpoint, textChannels, c => c.Id,
                async channel =>
                {
                    logger.LogInformation("Backfilling messages for channel {ChannelName} ({ChannelId}) in guild {GuildId} from cursor {ResumeCursor}",
                        channel.Name, channel.Id, guildId, ctx.Checkpoint.LastProcessedId?.ToString() ?? "start");
                    await BackfillChannelMessagesAsync(ctx.Db, userService, guildEntity, channel, ctx.Checkpoint, afterTimestampUtc, cancellationToken);
                },
                logger, cancellationToken);

            return BackfillOutcome.Completed;
        }, cancellationToken);

    private async Task BackfillChannelMessagesAsync(
        DiscordDbContext db,
        UserService userService,
        GuildEntity guildEntity,
        DiscordChannel channel,
        BackfillCheckpointEntity checkpoint,
        DateTime? afterTimestampUtc,
        CancellationToken cancellationToken)
    {
        var channelEntity = await db.Channels.FirstOrDefaultAsync(c => c.DiscordId == channel.Id, cancellationToken);

        if (channelEntity is null)
            logger.LogWarning("Channel {ChannelId} not found in database, messages will have null channel FK", channel.Id);

        var beforeId = checkpoint.LastProcessedId;
        var hasMore = true;
        var batchNum = 0;
        var totalInserted = 0;
        var totalCompleted = 0;
        var exitReason = "unknown";

        while (hasMore)
        {
            cancellationToken.ThrowIfCancellationRequested();
            batchNum++;

            var (messages, fetchFailure) = await FetchMessageBatchAsync(db, channel, checkpoint, beforeId, BatchSize, logger, cancellationToken);
            if (fetchFailure is not null)
            {
                exitReason = fetchFailure;
                break;
            }

            if (messages!.Count == 0)
            {
                logger.LogDebug(
                    "Channel {ChannelName} batch {BatchNum} returned no messages before cursor {BeforeId}; stopping",
                    channel.Name, batchNum, beforeId);
                hasMore = false;
                exitReason = "API returned 0";
                break;
            }

            // #124 diagnostic: per-batch trace of why per-channel loops terminated at ~one
            // batch in auto-startup runs but went deep when manually triggered.
            logger.LogDebug(
                "Channel {ChannelName} batch {BatchNum} fetched {MessageCount} messages, newest {NewestMessageId} ({NewestTimestampUtc:O}), oldest {OldestMessageId} ({OldestTimestampUtc:O})",
                channel.Name, batchNum, messages.Count,
                messages.First().Id, messages.First().Timestamp.UtcDateTime,
                messages.Last().Id, messages.Last().Timestamp.UtcDateTime);

            foreach (var message in messages)
            {
                try
                {
                    if (await TryInsertBackfilledMessageAsync(db, userService, message, channelEntity, guildEntity, channel, cancellationToken))
                    {
                        checkpoint.ProcessedCount++;
                        totalInserted++;
                    }
                    else if (await FillMissingDetailsAsync(db, message, cancellationToken))
                    {
                        totalCompleted++;
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to process message {MessageId}", message.Id);
                    await RecordErrorAsync(db, checkpoint, ex, cancellationToken);
                }
            }

            beforeId = messages.Last().Id;
            checkpoint.LastProcessedId = beforeId;
            await db.SaveChangesAsync(cancellationToken);

            // Stop scrolling once the oldest message in the batch is older than
            // the requested window. We still keep the messages we just inserted
            // (overshoot by up to one batch is safer than undershoot).
            if (afterTimestampUtc.HasValue &&
                messages.Min(m => m.Timestamp).UtcDateTime < afterTimestampUtc.Value)
            {
                hasMore = false;
                exitReason = $"afterTimestampUtc reached ({afterTimestampUtc:O})";
                break;
            }

            // Respect rate limits
            await Task.Delay(DelayBetweenBatches, cancellationToken);
        }

        logger.LogInformation(
            "Channel {ChannelName} ({ChannelId}) done after {BatchCount} batches: inserted {InsertedCount} messages, filled the details of {CompletedCount}, stopped because {ExitReason}, cursor at {BeforeId}",
            channel.Name, channel.Id, batchNum, totalInserted, totalCompleted, exitReason, beforeId);
    }

    private async Task<bool> TryInsertBackfilledMessageAsync(
        DiscordDbContext db,
        UserService userService,
        DiscordMessage message,
        ChannelEntity? channelEntity,
        GuildEntity guildEntity,
        DiscordChannel channel,
        CancellationToken cancellationToken)
    {
        if (message.Author is null)
        {
            logger.LogDebug("Message {MessageId} has null author, skipping", message.Id);
            return false;
        }

        var exists = await db.Messages.AnyAsync(m => m.DiscordId == message.Id, cancellationToken);
        if (exists) return false;

        // Upsert the author only for messages we are about to insert (#297): re-scrolled batches
        // contain already-stored messages whose author payloads can differ in shape between
        // Discord surfaces (e.g. the deactivated Clyde bot flip-flops username casing and
        // global_name presence), churning user_name_history on every run. Current members are
        // kept fresh by MembersBackfillJob and live events.
        await userService.UpsertUserAsync(message.Author);

        var authorEntity = await db.Users.FirstOrDefaultAsync(u => u.DiscordId == message.Author.Id, cancellationToken);

        // §P2.6: MessageEntity.ChannelId/GuildId/AuthorId are NOT NULL. Skip
        // if any required FK row hasn't been backfilled yet — next run of
        // the corresponding backfill job + the next MessagesBackfillJob will
        // pick it up.
        if (channelEntity is null || authorEntity is null)
        {
            logger.LogWarning(
                "Skipping backfill insert for message {MessageId}: channel resolved {ChannelPresent}, author resolved {AuthorPresent}",
                message.Id, channelEntity is not null, authorEntity is not null);
            return false;
        }

        var attachmentsJson = MessageJson.Attachments(message.Attachments);
        var embedsJson = MessageJson.Embeds(message.Embeds);

        db.Messages.Add(MessageRow.Build(message, guildEntity.Id, channelEntity.Id, authorEntity.Id));

        // Symmetric provenance marker: every backfilled message gets a
        // message_events row with EventType=Backfilled. Mirrors
        // ReactionsBackfillJob's ReactionEventType.Backfilled pattern.
        // RawEventJson is null because backfill came via REST, not gateway.
        db.MessageEvents.Add(BuildBackfilledMessageEvent(message, channel, guildEntity, attachmentsJson, embedsJson));

        return true;
    }

    // For a row stored before the type, stickers, poll and forward had a column: only these four, and only
    // where they are null. An edit made since then belongs to the live handler, which also keeps its history.
    internal static async Task<bool> FillMissingDetailsAsync(
        DiscordDbContext db, DiscordMessage message, CancellationToken cancellationToken)
    {
        var details = MessageDetails.Of(message);
        if (details.Type is null)
            return false;

        return await db.Messages
            .Where(m => m.DiscordId == message.Id && m.Type == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.Type, details.Type)
                .SetProperty(m => m.StickersJson, m => m.StickersJson ?? details.StickersJson)
                .SetProperty(m => m.PollJson, m => m.PollJson ?? details.PollJson)
                .SetProperty(m => m.ForwardJson, m => m.ForwardJson ?? details.ForwardJson), cancellationToken) > 0;
    }

    private static MessageEventEntity BuildBackfilledMessageEvent(
        DiscordMessage message,
        DiscordChannel channel,
        GuildEntity guildEntity,
        string? attachmentsJson,
        string? embedsJson) => new MessageEventEntity
        {
            MessageDiscordId = message.Id,
            ChannelDiscordId = channel.Id,
            AuthorDiscordId = message.Author!.Id,
            GuildDiscordId = guildEntity.DiscordId,
            EventType = MessageEventType.Backfilled,
            Content = string.IsNullOrEmpty(message.Content) ? null : message.Content,
            HasAttachments = message.Attachments.Count > 0,
            HasEmbeds = message.Embeds.Count > 0,
            ReplyToMessageDiscordId = MessageRow.ReplyTo(message),
            AttachmentsJson = attachmentsJson,
            EmbedsJson = embedsJson,
            EventTimestampUtc = message.Timestamp.UtcDateTime,
            ReceivedAtUtc = DateTime.UtcNow,
            RawEventJson = null
        };
}
