using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;

namespace DiscordEventService.Services.EventHandlers;

internal sealed class GuildUpdateEventHandler(EventPipeline pipeline) :
    IEventHandler<GuildUpdatedEventArgs>
{
    public async Task HandleEventAsync(DiscordClient sender, GuildUpdatedEventArgs e)
    {
        // Before the pipeline and its database work: DSharpPlus changes the cached guild in place on the next update.
        var guildEvent = new GuildEventEntity
        {
            GuildDiscordId = e.GuildAfter.Id,
            EventType = GuildEventType.Updated,
        };

        // DSharpPlus hands over null for a guild it has not cached.
        if (e.GuildBefore is not null)
            AddChanges(guildEvent, e.GuildBefore, e.GuildAfter);

        await pipeline.ExecuteAsync(e, "GuildUpdatedEvent", nameof(GuildUpdateEventHandler),
            e.GuildAfter.Id, null, null, async ctx =>
            {
                if (e.GuildBefore is null)
                    ctx.Logger.LogWarning("GuildUpdated for guild {GuildId} without its earlier state; stored without the changes", e.GuildAfter.Id);

                (guildEvent.EventTimestampUtc, guildEvent.ReceivedAtUtc, guildEvent.RawEventJson) = (ctx.ReceivedAtUtc, ctx.ReceivedAtUtc, ctx.RawJson);
                ctx.Db.GuildEvents.Add(guildEvent);
                await ctx.Db.SaveChangesAsync();
            });
    }

    private static void AddChanges(GuildEventEntity guildEvent, DiscordGuild before, DiscordGuild after)
    {
        guildEvent.ChangesJson = ChangeSet.OfGuild(before, after).ToJson();

        if (before.Name != after.Name)
            (guildEvent.NameBefore, guildEvent.NameAfter) = (before.Name, after.Name);

        if (before.IconHash != after.IconHash)
            (guildEvent.IconHashBefore, guildEvent.IconHashAfter) = (before.IconHash, after.IconHash);

        if (before.OwnerId != after.OwnerId)
            (guildEvent.OwnerDiscordIdBefore, guildEvent.OwnerDiscordIdAfter) = (before.OwnerId, after.OwnerId);
    }
}
