using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services.EventHandlers;

internal sealed class ChannelEventHandler(EventPipeline pipeline) :
    IEventHandler<ChannelCreatedEventArgs>,
    IEventHandler<ChannelUpdatedEventArgs>,
    IEventHandler<ChannelDeletedEventArgs>,
    IEventHandler<ChannelPinsUpdatedEventArgs>,
    IEventHandler<VoiceChannelStatusUpdatedEventArgs>,
    IEventHandler<VoiceChannelStartTimeUpdatedEventArgs>
{
    public async Task HandleEventAsync(DiscordClient sender, ChannelCreatedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "ChannelCreated", nameof(ChannelEventHandler),
            e.Guild.Id, e.Channel.Id, null, async ctx =>
            {
                var channelUpsert = ctx.Services.GetRequiredService<ChannelUpsertService>();
                // Resolve the required guild FK via the shared resolver: on a miss it logs and
                // records a FailedEvent instead of flowing Guid.Empty into a fresh channels row
                // (#292). The ChannelEvent timeline row is FK-free and still lands below.
                var fks = await ctx.Services.GetRequiredService<FkResolver>()
                    .ResolveAsync(ctx, e.Guild, $"ChannelCreated ChannelId={e.Channel.Id}");

                // Upsert the channel (handles the 23505 race internally) before staging the event,
                // then commit channel + event together. ExecutionStrategy is required because
                // EnableRetryOnFailure is configured on the DbContext.
                var strategy = ctx.Db.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    // Reset the tracker so an EnableRetryOnFailure retry doesn't re-stage entities
                    // left Added by a rolled-back attempt.
                    ctx.Db.ChangeTracker.Clear();
                    await using var tx = await ctx.Db.Database.BeginTransactionAsync();

                    if (fks.Success)
                        await channelUpsert.UpsertChannelAsync(e.Channel, fks.GuildId);

                    ctx.Db.ChannelEvents.Add(BuildChannelCreatedEvent(e, ctx));
                    await ctx.Db.SaveChangesAsync();
                    await tx.CommitAsync();
                });
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, ChannelUpdatedEventArgs e)
    {
        // DSharpPlus hands over null for a channel it has not cached; it caches it on the same event.
        if (e.ChannelBefore is null || e.ChannelAfter is null)
        {
            await pipeline.ExecuteAsync(e, "ChannelUpdated", nameof(ChannelEventHandler), e.Guild?.Id ?? 0, null, null, ctx =>
            {
                ctx.Logger.LogWarning("ChannelUpdated for a channel that is not cached; see gateway_frames for its data");
                return Task.CompletedTask;
            });
            return;
        }

        await pipeline.ExecuteAsync(e, "ChannelUpdated", nameof(ChannelEventHandler),
            e.ChannelAfter.Guild.Id, e.ChannelAfter.Id, null, async ctx =>
            {
                var channelUpsert = ctx.Services.GetRequiredService<ChannelUpsertService>();
                // Shared resolver: a guild miss must not flow Guid.Empty into a fresh channels row (#292).
                var fks = await ctx.Services.GetRequiredService<FkResolver>()
                    .ResolveAsync(ctx, e.ChannelAfter.Guild, $"ChannelUpdated ChannelId={e.ChannelAfter.Id}");

                var channelEvent = new ChannelEventEntity
                {
                    ChannelDiscordId = e.ChannelAfter.Id,
                    GuildDiscordId = e.ChannelAfter.Guild.Id,
                    ChannelType = (int)e.ChannelAfter.Type,
                    EventType = ChannelEventType.Updated,
                    ChangesJson = ChangeSet.OfChannel(e.ChannelBefore, e.ChannelAfter).ToJson(),
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                };

                if (e.ChannelBefore.Name != e.ChannelAfter.Name)
                {
                    channelEvent.NameBefore = e.ChannelBefore.Name;
                    channelEvent.NameAfter = e.ChannelAfter.Name;
                }

                if (e.ChannelBefore.Topic != e.ChannelAfter.Topic)
                {
                    channelEvent.TopicBefore = e.ChannelBefore.Topic;
                    channelEvent.TopicAfter = e.ChannelAfter.Topic;
                }

                if (e.ChannelBefore.Position != e.ChannelAfter.Position)
                {
                    channelEvent.PositionBefore = e.ChannelBefore.Position;
                    channelEvent.PositionAfter = e.ChannelAfter.Position;
                }

                // Channel row + event row must commit together. ExecutionStrategy is
                // required because EnableRetryOnFailure is configured on the DbContext.
                var strategy = ctx.Db.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    // Reset the tracker so an EnableRetryOnFailure retry doesn't re-stage entities
                    // left Added by a rolled-back attempt.
                    ctx.Db.ChangeTracker.Clear();
                    await using var tx = await ctx.Db.Database.BeginTransactionAsync();

                    // Through the shared seam so an update for a channel we never saw creates
                    // the row instead of being dropped.
                    if (fks.Success)
                        await channelUpsert.UpsertChannelAsync(e.ChannelAfter, fks.GuildId);

                    ctx.Db.ChannelEvents.Add(channelEvent);
                    await ctx.Db.SaveChangesAsync();
                    await tx.CommitAsync();
                });
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, ChannelDeletedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "ChannelDeleted", nameof(ChannelEventHandler),
            e.Guild.Id, e.Channel.Id, null, async ctx =>
            {
                var channelEntity = await ctx.Db.Channels
                    .FirstOrDefaultAsync(c => c.DiscordId == e.Channel.Id);

                if (channelEntity is not null)
                {
                    channelEntity.IsDeleted = true;
                    channelEntity.DeletedAtUtc = ctx.ReceivedAtUtc;
                }

                ctx.Db.ChannelEvents.Add(new ChannelEventEntity
                {
                    ChannelDiscordId = e.Channel.Id,
                    GuildDiscordId = e.Guild.Id,
                    ChannelType = (int)e.Channel.Type,
                    EventType = ChannelEventType.Deleted,
                    NameBefore = e.Channel.Name,
                    TopicBefore = e.Channel.Topic,
                    PositionBefore = e.Channel.Position,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, ChannelPinsUpdatedEventArgs e)
    {
        // PinEventHandler writes the raw row.
        await pipeline.ExecuteAsync(e, "ChannelPinsUpdatedChannel", nameof(ChannelEventHandler),
            e.Guild?.Id ?? 0, e.Channel.Id, null, async ctx =>
            {
                ctx.Db.ChannelEvents.Add(new ChannelEventEntity
                {
                    ChannelDiscordId = e.Channel.Id,
                    GuildDiscordId = e.Guild?.Id ?? 0,
                    ChannelType = (int)e.Channel.Type,
                    EventType = ChannelEventType.PinsUpdated,
                    EventTimestampUtc = e.LastPinTimestamp?.UtcDateTime ?? ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                });

                await ctx.Db.SaveChangesAsync();
            }, logRawEvent: false);
    }

    public Task HandleEventAsync(DiscordClient sender, VoiceChannelStatusUpdatedEventArgs e) =>
        StoreVoiceChannelEventAsync(e, "VoiceChannelStatusUpdated", e.Guild, e.Channel, ChannelEventType.VoiceStatusUpdated,
            // Discord removes a status with an empty text or with null.
            row => row.VoiceStatus = string.IsNullOrEmpty(e.Status) ? null : e.Status);

    public Task HandleEventAsync(DiscordClient sender, VoiceChannelStartTimeUpdatedEventArgs e) =>
        StoreVoiceChannelEventAsync(e, "VoiceChannelStartTimeUpdated", e.Guild, e.Channel, ChannelEventType.VoiceStartTimeUpdated,
            row => row.VoiceStartedAtUtc = e.StartTime?.UtcDateTime);

    // DSharpPlus hands over null for a guild or a channel it has not cached, and then the id is only in gateway_frames.
    private Task StoreVoiceChannelEventAsync<TEventArgs>(
        TEventArgs e, string eventName, DiscordGuild? guild, DiscordChannel? channel,
        ChannelEventType eventType, Action<ChannelEventEntity> setValue) where TEventArgs : class =>
        pipeline.ExecuteAsync(e, eventName, nameof(ChannelEventHandler),
            guild?.Id ?? 0, channel?.Id, null, async ctx =>
            {
                if (guild is null || channel is null)
                {
                    ctx.Logger.LogWarning("{EventName} for a channel that is not cached; see gateway_frames for its id", eventName);
                    return;
                }

                var row = new ChannelEventEntity
                {
                    ChannelDiscordId = channel.Id,
                    GuildDiscordId = guild.Id,
                    ChannelType = (int)channel.Type,
                    EventType = eventType,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                };
                setValue(row);

                ctx.Db.ChannelEvents.Add(row);
                await ctx.Db.SaveChangesAsync();
            });

    private static ChannelEventEntity BuildChannelCreatedEvent(ChannelCreatedEventArgs e, EventContext ctx) => new ChannelEventEntity
    {
        ChannelDiscordId = e.Channel.Id,
        GuildDiscordId = e.Guild.Id,
        ChannelType = (int)e.Channel.Type,
        EventType = ChannelEventType.Created,
        NameAfter = e.Channel.Name,
        TopicAfter = e.Channel.Topic,
        PositionAfter = e.Channel.Position,
        EventTimestampUtc = ctx.ReceivedAtUtc,
        ReceivedAtUtc = ctx.ReceivedAtUtc,
        RawEventJson = ctx.RawJson,
    };
}
