using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services.EventHandlers;

internal sealed class IntegrationEventHandler(EventPipeline pipeline) :
    IEventHandler<IntegrationCreatedEventArgs>,
    IEventHandler<IntegrationUpdatedEventArgs>,
    IEventHandler<IntegrationDeletedEventArgs>
{
    public async Task HandleEventAsync(DiscordClient sender, IntegrationCreatedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "IntegrationCreated", nameof(IntegrationEventHandler),
            e.Guild.Id, null, null, async ctx =>
            {
                await UpsertIntegrationAsync(ctx, e.Guild, e.Integration);

                ctx.Db.IntegrationEvents.Add(new IntegrationEventEntity
                {
                    IntegrationDiscordId = e.Integration.Id,
                    GuildDiscordId = e.Guild.Id,
                    EventType = IntegrationEventType.Created,
                    Name = e.Integration.Name,
                    Type = e.Integration.Type,
                    IsEnabled = e.Integration.IsEnabled,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, IntegrationUpdatedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "IntegrationUpdated", nameof(IntegrationEventHandler),
            e.Guild.Id, null, null, async ctx =>
            {
                await UpsertIntegrationAsync(ctx, e.Guild, e.Integration);

                ctx.Db.IntegrationEvents.Add(new IntegrationEventEntity
                {
                    IntegrationDiscordId = e.Integration.Id,
                    GuildDiscordId = e.Guild.Id,
                    EventType = IntegrationEventType.Updated,
                    Name = e.Integration.Name,
                    Type = e.Integration.Type,
                    IsEnabled = e.Integration.IsEnabled,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    public async Task HandleEventAsync(DiscordClient sender, IntegrationDeletedEventArgs e)
    {
        await pipeline.ExecuteAsync(e, "IntegrationDeleted", nameof(IntegrationEventHandler),
            e.Guild.Id, null, null, async ctx =>
            {
                await ctx.Db.Integrations
                    .Where(i => i.DiscordId == e.IntegrationId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(i => i.IsDeleted, true)
                        .SetProperty(i => i.DeletedAtUtc, (DateTime?)ctx.ReceivedAtUtc));

                ctx.Db.IntegrationEvents.Add(new IntegrationEventEntity
                {
                    IntegrationDiscordId = e.IntegrationId,
                    GuildDiscordId = e.Guild.Id,
                    EventType = IntegrationEventType.Deleted,
                    ApplicationDiscordId = e.Applicationid,
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                });

                await ctx.Db.SaveChangesAsync();
            });
    }

    // The shared resolver logs a miss and records a FailedEvent, so no Guid.Empty reaches the row (#292). The
    // IntegrationEvent row has no foreign key and lands anyway.
    private static async Task UpsertIntegrationAsync(EventContext ctx, DiscordGuild guild, DiscordIntegration integration)
    {
        var fks = await ctx.Services.GetRequiredService<FkResolver>().ResolveAsync(ctx, guild, $"IntegrationId={integration.Id}");
        if (!fks.Success)
            return;

        // DSharpPlus gives 0 when Discord sends no role.
        var roleId = integration.RoleId == 0 ? (ulong?)null : integration.RoleId;

        await ctx.Db.Integrations.UpsertAsync(
            i => i.DiscordId == integration.Id,
            s => s
                .SetProperty(i => i.Name, integration.Name)
                .SetProperty(i => i.Type, integration.Type)
                .SetProperty(i => i.IsEnabled, integration.IsEnabled)
                .SetProperty(i => i.IsSyncing, integration.IsSyncing)
                .SetProperty(i => i.RoleDiscordId, roleId)
                .SetProperty(i => i.ExpireBehavior, integration.ExpireBehavior)
                .SetProperty(i => i.ExpireGracePeriod, integration.ExpireGracePeriod)
                .SetProperty(i => i.IsDeleted, false)
                .SetProperty(i => i.DeletedAtUtc, (DateTime?)null),
            () => new IntegrationEntity
            {
                DiscordId = integration.Id,
                GuildId = fks.GuildId,
                Name = integration.Name,
                Type = integration.Type,
                IsEnabled = integration.IsEnabled,
                IsSyncing = integration.IsSyncing,
                RoleDiscordId = roleId,
                ExpireBehavior = integration.ExpireBehavior,
                ExpireGracePeriod = integration.ExpireGracePeriod,
            },
            i => i.Id);
    }
}
