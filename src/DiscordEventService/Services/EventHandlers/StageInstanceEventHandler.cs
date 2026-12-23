using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services.EventHandlers;

internal sealed class StageInstanceEventHandler(EventPipeline pipeline) :
    IEventHandler<StageInstanceCreatedEventArgs>,
    IEventHandler<StageInstanceUpdatedEventArgs>,
    IEventHandler<StageInstanceDeletedEventArgs>
{
    public async Task HandleEventAsync(DiscordClient sender, StageInstanceCreatedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "StageInstanceCreated", nameof(StageInstanceEventHandler),
            e.StageInstance.GuildId, e.StageInstance.ChannelId, null, async ctx =>
            {
                await UpsertStageInstanceAsync(ctx, e.StageInstance);

                ctx.Db.StageInstanceEvents.Add(new StageInstanceEventEntity
                {
                    StageInstanceDiscordId = e.StageInstance.Id,
                    GuildDiscordId = e.StageInstance.GuildId,
                    ChannelDiscordId = e.StageInstance.ChannelId,
                    EventType = StageInstanceEventType.Created,
                    TopicAfter = e.StageInstance.Topic,
                    PrivacyLevelAfter = (int)e.StageInstance.PrivacyLevel,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, StageInstanceUpdatedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "StageInstanceUpdated", nameof(StageInstanceEventHandler),
            e.StageInstanceAfter.GuildId, e.StageInstanceAfter.ChannelId, null, async ctx =>
            {
                await UpsertStageInstanceAsync(ctx, e.StageInstanceAfter);

                ctx.Db.StageInstanceEvents.Add(new StageInstanceEventEntity
                {
                    StageInstanceDiscordId = e.StageInstanceAfter.Id,
                    GuildDiscordId = e.StageInstanceAfter.GuildId,
                    ChannelDiscordId = e.StageInstanceAfter.ChannelId,
                    EventType = StageInstanceEventType.Updated,
                    TopicBefore = e.StageInstanceBefore?.Topic,
                    TopicAfter = e.StageInstanceAfter.Topic,
                    PrivacyLevelBefore = e.StageInstanceBefore is not null ? (int)e.StageInstanceBefore.PrivacyLevel : null,
                    PrivacyLevelAfter = (int)e.StageInstanceAfter.PrivacyLevel,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, StageInstanceDeletedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "StageInstanceDeleted", nameof(StageInstanceEventHandler),
            e.StageInstance.GuildId, e.StageInstance.ChannelId, null, async ctx =>
            {
                await ctx.Db.StageInstances
                    .Where(s => s.DiscordId == e.StageInstance.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(st => st.IsDeleted, true)
                        .SetProperty(st => st.DeletedAtUtc, (DateTime?)ctx.ReceivedAtUtc));

                ctx.Db.StageInstanceEvents.Add(new StageInstanceEventEntity
                {
                    StageInstanceDiscordId = e.StageInstance.Id,
                    GuildDiscordId = e.StageInstance.GuildId,
                    ChannelDiscordId = e.StageInstance.ChannelId,
                    EventType = StageInstanceEventType.Deleted,
                    TopicBefore = e.StageInstance.Topic,
                    PrivacyLevelBefore = (int)e.StageInstance.PrivacyLevel,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    // A miss costs only the stage_instances row and leaves a FailedEvent: the event row has no foreign key.
    private static async Task UpsertStageInstanceAsync(EventContext ctx, DiscordStageInstance stage)
    {
        var logContext = $"StageInstanceId={stage.Id} ChannelId={stage.ChannelId}";
        if (stage.Channel is not { } channel)
        {
            ctx.Logger.LogError("The channel of a stage is not cached; skipping its row for {LogContext}", logContext);
            await ctx.RecordFailureAsync(new InvalidOperationException($"The channel of a stage is not cached ({logContext})"));
            return;
        }

        var fks = await ctx.Services.GetRequiredService<FkResolver>().ResolveAsync(ctx, stage.Guild, channel, logContext);
        if (!fks.Success)
            return;

        await ctx.Db.StageInstances.UpsertAsync(
            s => s.DiscordId == stage.Id,
            s => s
                .SetProperty(x => x.Topic, stage.Topic)
                .SetProperty(x => x.PrivacyLevel, (int)stage.PrivacyLevel),
            () => new StageInstanceEntity
            {
                DiscordId = stage.Id,
                GuildId = fks.GuildId,
                ChannelId = fks.ChannelId,
                Topic = stage.Topic,
                PrivacyLevel = (int)stage.PrivacyLevel,
            },
            s => s.Id);
    }
}
