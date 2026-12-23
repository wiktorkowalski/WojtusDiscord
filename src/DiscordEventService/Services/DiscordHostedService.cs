using System.Net;
using DiscordEventService.Data.Entities.Core;
using DSharpPlus;
using DSharpPlus.Exceptions;

namespace DiscordEventService.Services;

internal sealed class DiscordHostedService(
    DiscordClient client,
    IServiceScopeFactory scopeFactory,
    GatewayWatchdog watchdog,
    ILogger<DiscordHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Resolve prior-session downtime BEFORE connecting. Once ConnectAsync
        // returns, DSharpPlus begins dispatching events that accumulated during
        // the gap; their handlers write raw_event_logs rows with
        // ReceivedAtUtc = now, which would pollute the tracker's maxReceivedAt
        // query and silently mask the real gap.
        try
        {
            using var scope = scopeFactory.CreateScope();
            var tracker = scope.ServiceProvider.GetRequiredService<DowntimeTrackerService>();
            await tracker.SettlePriorSessionAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Downtime tracker failed during StartAsync");
        }

        logger.LogInformation("Connecting to Discord...");
        try
        {
            await client.ConnectAsync();
            logger.LogInformation("Connected to Discord as {Username}", client.CurrentUser?.Username ?? "Unknown");
        }
        // DSharpPlus throws this for a 403 too, and a 403 can be a passing block at the edge of Discord.
        // Only a 401 is a rejected token.
        catch (UnauthorizedException ex) when (ex.Response.ResponseCode == HttpStatusCode.Unauthorized)
        {
            watchdog.Disarm();
            logger.LogCritical(ex, "Invalid Discord bot token - check Discord:Token configuration. Service will continue without Discord connection.");
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Failed to connect to Discord. Service will continue without Discord connection.");
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var tracker = scope.ServiceProvider.GetRequiredService<DowntimeTrackerService>();
            var isDeploy = Environment.GetEnvironmentVariable("DEPLOY_IN_PROGRESS") == "1";
            var deployVersion = Environment.GetEnvironmentVariable("DEPLOY_VERSION");
            await tracker.OpenDowntimeAsync(
                isDeploy ? BotDowntimeType.Deploy : BotDowntimeType.GracefulShutdown,
                BotDowntimeDetectionMethod.GracefulStop,
                isDeploy && !string.IsNullOrEmpty(deployVersion) ? $"deploy: {deployVersion}" : null,
                startedAtUtc: IsGatewayConnected() ? null : await tracker.ResolveDeadGatewayStartAsync());
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Downtime tracker failed during StopAsync");
        }

        logger.LogInformation("Disconnecting from Discord...");
        try
        {
            // Dispose, not DisconnectAsync: DSharpPlus Dispose disconnects again, and a second disconnect
            // throws GatewayConnectionException out of host dispose (Fatal on every stop since nightly-02624).
            // Dispose marks itself disposed first, so the container's later Dispose is a no-op.
            // Back to DisconnectAsync once DiscordClient.Dispose skips the disconnect when not connected.
            client.Dispose();
            logger.LogInformation("Disconnected from Discord successfully");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error during Discord disconnect");
        }
    }

    private bool IsGatewayConnected()
    {
        try
        {
            return client.AllShardsConnected;
        }
        catch (Exception ex)
        {
            // DSharpPlus throws here when the client never connected.
            logger.LogDebug(ex, "AllShardsConnected lookup failed at stop; treating the gateway as disconnected");
            return false;
        }
    }
}
