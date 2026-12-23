using System.Text.Json;
using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Infrastructure;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services.EventHandlers;

// AutoModEventHandler takes the same events and writes their raw row.
internal sealed class AutoModRuleEventHandler(EventPipeline pipeline) :
    IEventHandler<AutoModerationRuleCreatedEventArgs>,
    IEventHandler<AutoModerationRuleUpdatedEventArgs>,
    IEventHandler<AutoModerationRuleDeletedEventArgs>
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new SnowflakeJsonConverter() } };

    public async Task HandleEventAsync(DiscordClient sender, AutoModerationRuleCreatedEventArgs e)
    {
        // DSharpPlus annotates Rule nullable on this EventArgs, but the gateway payload always carries it.
        var guildDiscordId = e.Rule!.Guild?.Id ?? 0UL;
        var creatorDiscordId = e.Rule.Creator?.Id ?? 0UL;

        await pipeline.ExecuteAsync(e, "AutoModRuleCreatedRule", nameof(AutoModRuleEventHandler),
            guildDiscordId, null, creatorDiscordId, async ctx =>
            {
                await UpsertRuleAsync(ctx, e.Rule);

                ctx.Db.AutoModRuleEvents.Add(new AutoModRuleEventEntity
                {
                    RuleDiscordId = e.Rule.Id,
                    GuildDiscordId = guildDiscordId,
                    CreatorDiscordId = creatorDiscordId,
                    EventType = AutoModRuleEventType.Created,
                    Name = e.Rule.Name ?? string.Empty,
                    TriggerType = (int)e.Rule.TriggerType,
                    IsEnabled = e.Rule.IsEnabled,
                    ActionsJson = ToJson(e.Rule.Actions),
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                });

                await ctx.Db.SaveChangesAsync();
            }, logRawEvent: false);
    }

    public async Task HandleEventAsync(DiscordClient sender, AutoModerationRuleUpdatedEventArgs e)
    {
        // DSharpPlus annotates Rule nullable on this EventArgs, but the gateway payload always carries it.
        var guildDiscordId = e.Rule!.Guild?.Id ?? 0UL;

        await pipeline.ExecuteAsync(e, "AutoModRuleUpdatedRule", nameof(AutoModRuleEventHandler),
            guildDiscordId, null, e.Rule.Creator?.Id, async ctx =>
            {
                await UpsertRuleAsync(ctx, e.Rule);

                ctx.Db.AutoModRuleEvents.Add(new AutoModRuleEventEntity
                {
                    RuleDiscordId = e.Rule.Id,
                    GuildDiscordId = guildDiscordId,
                    CreatorDiscordId = e.Rule.Creator?.Id ?? 0,
                    EventType = AutoModRuleEventType.Updated,
                    Name = e.Rule.Name ?? string.Empty,
                    TriggerType = (int)e.Rule.TriggerType,
                    IsEnabled = e.Rule.IsEnabled,
                    ActionsJson = ToJson(e.Rule.Actions),
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                });

                await ctx.Db.SaveChangesAsync();
            }, logRawEvent: false);
    }

    public async Task HandleEventAsync(DiscordClient sender, AutoModerationRuleDeletedEventArgs e)
    {
        var guildDiscordId = e.Rule.Guild?.Id ?? 0UL;

        await pipeline.ExecuteAsync(e, "AutoModRuleDeletedRule", nameof(AutoModRuleEventHandler),
            guildDiscordId, null, e.Rule.Creator?.Id, async ctx =>
            {
                await ctx.Db.AutoModRules
                    .Where(r => r.DiscordId == e.Rule.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(r => r.IsDeleted, true)
                        .SetProperty(r => r.DeletedAtUtc, (DateTime?)ctx.ReceivedAtUtc));

                ctx.Db.AutoModRuleEvents.Add(new AutoModRuleEventEntity
                {
                    RuleDiscordId = e.Rule.Id,
                    GuildDiscordId = guildDiscordId,
                    CreatorDiscordId = e.Rule.Creator?.Id ?? 0,
                    EventType = AutoModRuleEventType.Deleted,
                    Name = e.Rule.Name ?? string.Empty,
                    TriggerType = (int)e.Rule.TriggerType,
                    IsEnabled = e.Rule.IsEnabled,
                    ActionsJson = ToJson(e.Rule.Actions),
                    EventTimestampUtc = ctx.ReceivedAtUtc,
                    ReceivedAtUtc = ctx.ReceivedAtUtc,
                    RawEventJson = ctx.RawJson,
                });

                await ctx.Db.SaveChangesAsync();
            }, logRawEvent: false);
    }

    private static string? ToJson<T>(T? value) where T : class =>
        value is null ? null : JsonSerializer.Serialize(value, JsonOptions);

    private static async Task UpsertRuleAsync(EventContext ctx, DiscordAutoModerationRule rule)
    {
        Guid? guildGuid = null;
        if (rule.Guild is not null)
        {
            var guildResult = await ctx.Services.GetRequiredService<GuildUpsertService>().UpsertGuildAsync(rule.Guild);
            guildGuid = guildResult.IsSuccess ? guildResult.Value : null;
        }

        Guid? creatorGuid = null;
        if (rule.Creator is not null)
        {
            var creatorResult = await ctx.Services.GetRequiredService<UserService>().UpsertUserAsync(rule.Creator);
            creatorGuid = creatorResult.IsSuccess ? creatorResult.Value : null;
        }

        var name = rule.Name ?? string.Empty;
        var (metadata, actions) = (ToJson(rule.Metadata), ToJson(rule.Actions));
        var (exemptRoles, exemptChannels) = (ToJson(rule.ExemptRoles), ToJson(rule.ExemptChannels));

        await ctx.Db.AutoModRules.UpsertAsync(
            r => r.DiscordId == rule.Id,
            s => s
                .SetProperty(r => r.GuildId, r => guildGuid ?? r.GuildId)
                .SetProperty(r => r.CreatorId, r => creatorGuid ?? r.CreatorId)
                .SetProperty(r => r.Name, name)
                .SetProperty(r => r.EventType, (int)rule.EventType)
                .SetProperty(r => r.TriggerType, (int)rule.TriggerType)
                .SetProperty(r => r.TriggerMetadataJson, metadata)
                .SetProperty(r => r.ActionsJson, actions)
                .SetProperty(r => r.ExemptRolesJson, exemptRoles)
                .SetProperty(r => r.ExemptChannelsJson, exemptChannels)
                .SetProperty(r => r.IsEnabled, rule.IsEnabled),
            () => new AutoModRuleEntity
            {
                DiscordId = rule.Id,
                GuildId = guildGuid,
                CreatorId = creatorGuid,
                Name = name,
                EventType = (int)rule.EventType,
                TriggerType = (int)rule.TriggerType,
                TriggerMetadataJson = metadata,
                ActionsJson = actions,
                ExemptRolesJson = exemptRoles,
                ExemptChannelsJson = exemptChannels,
                IsEnabled = rule.IsEnabled,
            },
            r => r.Id);
    }
}
