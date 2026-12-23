using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services.EventHandlers;

internal sealed class GuildEventHandler(EventPipeline pipeline, PresenceStatusTracker presenceStatuses) :
    IEventHandler<GuildCreatedEventArgs>,
    IEventHandler<GuildAvailableEventArgs>,
    IEventHandler<GuildUnavailableEventArgs>,
    IEventHandler<GuildUpdatedEventArgs>,
    IEventHandler<GuildDeletedEventArgs>
{
    public async Task HandleEventAsync(DiscordClient sender, GuildCreatedEventArgs e)
    {
        // Before the first await, so the first presence update of a member finds the statuses read.
        presenceStatuses.Seed(e.Guild);

        await SyncGuildAsync(e);
    }

    private async Task SyncGuildAsync(GuildCreatedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "GuildCreated", nameof(GuildEventHandler),
            e.Guild.Id, null, null, async ctx =>
            {
                ctx.Logger.LogInformation("GuildCreated received for guild {GuildId} ({GuildName})", e.Guild.Id, e.Guild.Name);

                // Upsert the guild (for its Guid) then every channel/role, all in one transaction
                // so a partial failure rolls back atomically. Each upsert handles its own 23505
                // race internally. ExecutionStrategy is required because EnableRetryOnFailure is
                // configured on the DbContext.
                var strategy = ctx.Db.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    // Reset the tracker so an EnableRetryOnFailure retry doesn't re-stage entities
                    // left Added by a rolled-back attempt.
                    ctx.Db.ChangeTracker.Clear();
                    await using var tx = await ctx.Db.Database.BeginTransactionAsync();

                    var guildResult = await ctx.Services.GetRequiredService<GuildUpsertService>()
                        .UpsertGuildAsync(e.Guild);
                    if (!guildResult.IsSuccess)
                        return;

                    await UpsertChannelsAndRolesAsync(
                        ctx.Services.GetRequiredService<ChannelUpsertService>(),
                        ctx.Services.GetRequiredService<RoleUpsertService>(),
                        e.Guild, guildResult.Value);

                    await tx.CommitAsync();
                });
            });
    }

    // It comes on every connection and after an outage of the guild. Only the second one ends something.
    public async Task HandleEventAsync(DiscordClient sender, GuildAvailableEventArgs e)
    {
        // Before the first await, as in GuildCreated. Not again after it: that would undo a newer presence update.
        presenceStatuses.Seed(e.Guild);

        // Before the sync, which is slow: the end of the outage is the arrival of this event. Only the id goes in,
        // because the sync stores the text of the whole guild.
        await pipeline.ExecuteAsync(new { GuildId = e.Guild.Id }, "GuildAvailable", nameof(GuildEventHandler), e.Guild.Id, null, null, async ctx =>
        {
            var latest = await ctx.Db.GuildEvents
                .Where(g => g.GuildDiscordId == e.Guild.Id
                    && (g.EventType == GuildEventType.Available
                        || g.EventType == GuildEventType.Unavailable
                        || g.EventType == GuildEventType.Left))
                .OrderByDescending(g => g.EventTimestampUtc)
                .Select(g => (GuildEventType?)g.EventType)
                .FirstOrDefaultAsync();
            if (latest is not GuildEventType.Unavailable)
                return;

            ctx.Logger.LogInformation("Guild {GuildId} is available again", e.Guild.Id);
            await AddGuildEventAsync(ctx, e.Guild.Id, GuildEventType.Available);
        }, logRawEvent: false);

        await SyncGuildAsync(e);
    }

    // An outage at Discord: no event of the guild arrives until GuildAvailable.
    public async Task HandleEventAsync(DiscordClient sender, GuildUnavailableEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "GuildUnavailable", nameof(GuildEventHandler), e.Guild.Id, null, null, async ctx =>
        {
            ctx.Logger.LogWarning("Guild {GuildId} is unavailable; Discord sends none of its events", e.Guild.Id);
            await AddGuildEventAsync(ctx, e.Guild.Id, GuildEventType.Unavailable);
        });
    }

    public async Task HandleEventAsync(DiscordClient sender, GuildUpdatedEventArgs e)
    {
        // Already raw-logged by GuildUpdateEventHandler; skip the duplicate raw row here.
        await pipeline.ExecuteAsync(e, "GuildUpdated", nameof(GuildEventHandler),
            e.GuildAfter.Id, null, null, async ctx =>
            {
                var existingGuild = await ctx.Db.Guilds
                    .Where(g => g.DiscordId == e.GuildAfter.Id)
                    .FirstOrDefaultAsync();
                if (existingGuild is not null)
                {
                    existingGuild.Name = e.GuildAfter.Name;
                    existingGuild.IconHash = e.GuildAfter.IconHash;
                    existingGuild.OwnerId = e.GuildAfter.OwnerId;

                    await ctx.Db.SaveChangesAsync();
                }
            }, logRawEvent: false);
    }

    public async Task HandleEventAsync(DiscordClient sender, GuildDeletedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "GuildDeleted", nameof(GuildEventHandler),
            e.Guild.Id, null, null, async ctx =>
            {
                var existingGuild = await ctx.Db.Guilds
                    .Where(g => g.DiscordId == e.Guild.Id)
                    .FirstOrDefaultAsync();
                if (existingGuild is not null)
                {
                    existingGuild.LeftAtUtc = ctx.ReceivedAtUtc;
                }

                ctx.Logger.LogWarning("The bot is no longer in guild {GuildId}", e.Guild.Id);
                await AddGuildEventAsync(ctx, e.Guild.Id, GuildEventType.Left);
            });
    }

    private static async Task AddGuildEventAsync(EventContext ctx, ulong guildId, GuildEventType eventType)
    {
        ctx.Db.GuildEvents.Add(new GuildEventEntity
        {
            GuildDiscordId = guildId,
            EventType = eventType,
            EventTimestampUtc = ctx.ReceivedAtUtc,
            ReceivedAtUtc = ctx.ReceivedAtUtc,
            RawEventJson = ctx.RawJson,
        });
        await ctx.Db.SaveChangesAsync();
    }

    // Per-entity upsert: each channel/role goes through the shared seam, which owns the
    // column map and absorbs the 23505 race a concurrent GuildCreate could otherwise cause
    // in a batched insert.
    private static async Task UpsertChannelsAndRolesAsync(
        ChannelUpsertService channelUpsert, RoleUpsertService roleUpsert, DiscordGuild guild, Guid guildGuid)
    {
        foreach (var channel in guild.Channels.Values)
            await channelUpsert.UpsertChannelAsync(channel, guildGuid);

        foreach (var role in guild.Roles.Values)
            await roleUpsert.UpsertRoleAsync(role, guildGuid);
    }
}
