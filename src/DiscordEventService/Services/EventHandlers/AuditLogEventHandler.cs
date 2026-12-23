using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.EventArgs;

namespace DiscordEventService.Services.EventHandlers;

// The raw log only, for the dashboard feed. DSharpPlus leaves out the target id and the options, and drops the
// entry of a kind it does not know, so AuditLogFrameParser fills audit_log_events from Discord's text.
internal sealed class AuditLogEventHandler(EventPipeline pipeline) :
    IEventHandler<GuildAuditLogCreatedEventArgs>
{
    // AuditLogEntry is null for such a kind (#298), although it is not annotated so.
    public Task HandleEventAsync(DiscordClient sender, GuildAuditLogCreatedEventArgs e) =>
        pipeline.ExecuteAsync(e, "GuildAuditLogCreated", nameof(AuditLogEventHandler),
            e.Guild.Id, null, e.AuditLogEntry?.UserResponsible?.Id, _ => Task.CompletedTask);
}
