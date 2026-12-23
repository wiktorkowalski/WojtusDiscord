using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services.EventHandlers;

internal sealed class ScheduledEventHandler(EventPipeline pipeline) :
    IEventHandler<ScheduledGuildEventCreatedEventArgs>,
    IEventHandler<ScheduledGuildEventUpdatedEventArgs>,
    IEventHandler<ScheduledGuildEventDeletedEventArgs>,
    IEventHandler<ScheduledGuildEventCompletedEventArgs>,
    IEventHandler<ScheduledGuildEventUserAddedEventArgs>,
    IEventHandler<ScheduledGuildEventUserRemovedEventArgs>
{
    public async Task HandleEventAsync(DiscordClient sender, ScheduledGuildEventCreatedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "ScheduledGuildEventCreated", nameof(ScheduledEventHandler),
            e.Guild.Id, e.Channel?.Id, CreatorIdOf(e.Event), async ctx =>
            {
                await UpsertScheduledEventAsync(ctx, e.Event);

                ctx.Db.ScheduledEvents.Add(new ScheduledEventEntity
                {
                    EventDiscordId = e.Event.Id,
                    GuildDiscordId = e.Guild.Id,
                    ChannelDiscordId = e.Channel?.Id,
                    CreatorDiscordId = CreatorIdOf(e.Event),
                    EventType = ScheduledEventEventType.Created,
                    Name = e.Event.Name,
                    Description = e.Event.Description,
                    Status = (int)e.Event.Status,
                    EntityType = (int)e.Event.Type,
                    ScheduledStartTimeUtc = e.Event.StartTime.UtcDateTime,
                    ScheduledEndTimeUtc = e.Event.EndTime?.UtcDateTime,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, ScheduledGuildEventUpdatedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "ScheduledGuildEventUpdated", nameof(ScheduledEventHandler),
            e.EventAfter.GuildId, e.EventAfter.ChannelId, CreatorIdOf(e.EventAfter), async ctx =>
            {
                await UpsertScheduledEventAsync(ctx, e.EventAfter);

                ctx.Db.ScheduledEvents.Add(new ScheduledEventEntity
                {
                    EventDiscordId = e.EventAfter.Id,
                    GuildDiscordId = e.EventAfter.GuildId,
                    ChannelDiscordId = e.EventAfter.ChannelId,
                    CreatorDiscordId = CreatorIdOf(e.EventAfter),
                    EventType = ScheduledEventEventType.Updated,
                    Name = e.EventAfter.Name,
                    Description = e.EventAfter.Description,
                    Status = (int)e.EventAfter.Status,
                    EntityType = (int)e.EventAfter.Type,
                    ScheduledStartTimeUtc = e.EventAfter.StartTime.UtcDateTime,
                    ScheduledEndTimeUtc = e.EventAfter.EndTime?.UtcDateTime,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, ScheduledGuildEventDeletedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "ScheduledGuildEventDeleted", nameof(ScheduledEventHandler),
            e.Event.GuildId, e.Event.ChannelId, CreatorIdOf(e.Event), async ctx =>
            {
                await ctx.Db.GuildScheduledEvents
                    .Where(s => s.DiscordId == e.Event.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.IsDeleted, true)
                        .SetProperty(x => x.DeletedAtUtc, (DateTime?)ctx.ReceivedAtUtc));

                ctx.Db.ScheduledEvents.Add(new ScheduledEventEntity
                {
                    EventDiscordId = e.Event.Id,
                    GuildDiscordId = e.Event.GuildId,
                    ChannelDiscordId = e.Event.ChannelId,
                    CreatorDiscordId = CreatorIdOf(e.Event),
                    EventType = ScheduledEventEventType.Deleted,
                    Description = e.Event.Description,
                    EntityType = (int)e.Event.Type,
                    ScheduledStartTimeUtc = e.Event.StartTime.UtcDateTime,
                    ScheduledEndTimeUtc = e.Event.EndTime?.UtcDateTime,
                    Name = e.Event.Name,
                    Status = (int)e.Event.Status,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, ScheduledGuildEventCompletedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "ScheduledGuildEventCompleted", nameof(ScheduledEventHandler),
            e.Event.GuildId, e.Event.ChannelId, CreatorIdOf(e.Event), async ctx =>
            {
                await UpsertScheduledEventAsync(ctx, e.Event);

                ctx.Db.ScheduledEvents.Add(new ScheduledEventEntity
                {
                    EventDiscordId = e.Event.Id,
                    GuildDiscordId = e.Event.GuildId,
                    ChannelDiscordId = e.Event.ChannelId,
                    CreatorDiscordId = CreatorIdOf(e.Event),
                    EventType = ScheduledEventEventType.Completed,
                    Description = e.Event.Description,
                    EntityType = (int)e.Event.Type,
                    ScheduledStartTimeUtc = e.Event.StartTime.UtcDateTime,
                    ScheduledEndTimeUtc = e.Event.EndTime?.UtcDateTime,
                    Name = e.Event.Name,
                    Status = (int)e.Event.Status,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, ScheduledGuildEventUserAddedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "ScheduledGuildEventUserAdded", nameof(ScheduledEventHandler),
            e.Guild.Id, null, e.User.Id, async ctx =>
            {
                await ctx.Db.GuildScheduledEvents
                    .Where(s => s.DiscordId == e.Event.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.UserCount, x => x.UserCount + 1));

                ctx.Db.ScheduledEvents.Add(new ScheduledEventEntity
                {
                    EventDiscordId = e.Event.Id,
                    GuildDiscordId = e.Guild.Id,
                    EventType = ScheduledEventEventType.UserAdded,
                    UserDiscordId = e.User.Id,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, ScheduledGuildEventUserRemovedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "ScheduledGuildEventUserRemoved", nameof(ScheduledEventHandler),
            e.Guild.Id, null, e.User.Id, async ctx =>
            {
                await ctx.Db.GuildScheduledEvents
                    .Where(s => s.DiscordId == e.Event.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.UserCount, x => x.UserCount > 0 ? x.UserCount - 1 : 0));

                ctx.Db.ScheduledEvents.Add(new ScheduledEventEntity
                {
                    EventDiscordId = e.Event.Id,
                    GuildDiscordId = e.Guild.Id,
                    EventType = ScheduledEventEventType.UserRemoved,
                    UserDiscordId = e.User.Id,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    // The creator object comes only with the creation; the id comes with every event.
    private static ulong? CreatorIdOf(DiscordScheduledGuildEvent evt) => evt.CreatorId ?? evt.Creator?.Id;

    private static async Task UpsertScheduledEventAsync(EventContext ctx, DiscordScheduledGuildEvent evt)
    {
        var db = ctx.Db;

        // A miss costs only the guild_scheduled_events row and leaves a FailedEvent.
        var fks = await ctx.Services.GetRequiredService<FkResolver>().ResolveAsync(ctx, evt.Guild, $"ScheduledEventId={evt.Id}");
        if (!fks.Success)
            return;

        Guid? channelGuid = null;
        if (evt.Channel is { } channel)
        {
            var channelResult = await ctx.Services.GetRequiredService<ChannelUpsertService>().UpsertChannelAsync(channel, fks.GuildId);
            channelGuid = channelResult.IsSuccess ? channelResult.Value : null;
        }

        Guid? creatorGuid = null;
        if (CreatorIdOf(evt) is { } creatorId)
        {
            var creator = evt.Creator ?? evt.Guild.Members.GetValueOrDefault(creatorId);
            if (creator?.Username is not null)
                await ctx.Services.GetRequiredService<UserService>().UpsertUserAsync(creator);

            creatorGuid = await db.Users.Where(u => u.DiscordId == creatorId).Select(u => (Guid?)u.Id).FirstOrDefaultAsync();
        }

        var existing = await db.GuildScheduledEvents.FirstOrDefaultAsync(s => s.DiscordId == evt.Id);
        if (existing is null)
        {
            existing = new GuildScheduledEventEntity { DiscordId = evt.Id };
            db.GuildScheduledEvents.Add(existing);
        }

        existing.GuildId = fks.GuildId;
        existing.ChannelId = channelGuid;
        existing.CreatorId = creatorGuid;
        existing.Name = evt.Name;
        existing.Description = evt.Description;
        existing.Status = (int)evt.Status;
        existing.EntityType = (int)evt.Type;
        existing.ScheduledStartTimeUtc = evt.StartTime.UtcDateTime;
        existing.ScheduledEndTimeUtc = evt.EndTime?.UtcDateTime;
        existing.EntityMetadataLocation = evt.Metadata?.Location;
        existing.IsDeleted = false;
        existing.DeletedAtUtc = null;
    }
}
