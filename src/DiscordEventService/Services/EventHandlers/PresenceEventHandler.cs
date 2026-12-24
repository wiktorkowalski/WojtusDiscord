using DiscordEventService.Data.Entities.Events;
using DiscordEventService.Services.GatewayFrames;
using DiscordEventService.Services.Pipeline;
using DSharpPlus;
using DSharpPlus.Entities;
using DSharpPlus.EventArgs;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services.EventHandlers;

internal sealed class PresenceEventHandler(EventPipeline pipeline, PresenceStatusTracker statuses, FrameDetails details) :
    IEventHandler<PresenceUpdatedEventArgs>
{
    public async Task HandleEventAsync(DiscordClient sender, PresenceUpdatedEventArgs args)
    {
        // Before the first await: DSharpPlus changes the same presence object on the next event.
        var change = PresenceChange.From(args, statuses, details);

        await pipeline.ExecuteAsync(BuildRawEventDto(change), "PresenceUpdated", nameof(PresenceEventHandler),
            change.GuildId, null, change.User.Id, async ctx =>
            {
                // Presence row, the user upsert, and activity tracking are one logical event:
                // wrap them in a single transaction so a mid-flight failure can't leave a presence
                // record with no activity tracking. ExecutionStrategy is required because
                // EnableRetryOnFailure is configured; the top-of-delegate ChangeTracker.Clear keeps a
                // retry from re-staging this attempt's entities. UpsertUserAsync runs inside the
                // ambient transaction (it never opens its own), so the user update + name history
                // commit atomically with the presence and activity rows.
                var strategy = ctx.Db.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    ctx.Db.ChangeTracker.Clear();
                    await using var tx = await ctx.Db.Database.BeginTransactionAsync();

                    ctx.Db.PresenceEvents.Add(BuildPresenceEvent(change, ctx));

                    await ctx.Db.SaveChangesAsync();

                    // Track activities in ActivityEntity — upsert the user first so we never silently
                    // skip activity tracking for unknown users (87k presence events historically).
                    var userId = await ResolveUserIdAsync(ctx, change.User);
                    if (userId is not null)
                    {
                        // DSharpPlus drops the activities of a user it sees for the first time, so an
                        // empty list there ends nothing, unless the user went offline.
                        await ActivityTracker.ApplyAsync(
                            ctx.Db, userId.Value, guildId: null, change.ActivitiesBefore, change.ActivitiesAfter,
                            canEnd: change.ActivitiesBefore is not null || change.IsOffline, ctx.ReceivedAtUtc);
                        await ctx.Db.SaveChangesAsync();
                    }
                    else
                    {
                        ctx.Logger.LogWarning("Skipping activity tracking: no User row for {UserId}", change.User.Id);
                    }

                    await tx.CommitAsync();
                });

                ctx.Logger.LogDebug("Recorded presence event for user {UserId}", change.User.Id);
            });
    }

    // Discord promises only the id of a presence user. Without a name there is nothing to upsert.
    private static async Task<Guid?> ResolveUserIdAsync(EventContext ctx, DiscordUser user)
    {
        if (user.Username is null)
            return await ctx.Db.Users.Where(u => u.DiscordId == user.Id).Select(u => (Guid?)u.Id).FirstOrDefaultAsync();

        var result = await ctx.Services.GetRequiredService<UserService>().UpsertUserAsync(user);
        return result.IsSuccess ? result.Value : null;
    }

    // A DTO rather than the raw event args: DSharpPlus internals don't serialize cleanly.
    private static object BuildRawEventDto(PresenceChange change) => new
    {
        UserId = change.User.Id,
        change.GuildId,
        change.Status,
        Before = new { change.Before.Desktop, change.Before.Mobile, change.Before.Web, Activities = change.ActivitiesBefore },
        After = new { change.After.Desktop, change.After.Mobile, change.After.Web, Activities = change.ActivitiesAfter }
    };

    private static PresenceEventEntity BuildPresenceEvent(PresenceChange change, EventContext ctx) => new PresenceEventEntity
    {
        UserDiscordId = change.User.Id,
        GuildDiscordId = change.GuildId,

        DesktopStatusBefore = change.Before.Desktop,
        MobileStatusBefore = change.Before.Mobile,
        WebStatusBefore = change.Before.Web,

        DesktopStatusAfter = change.After.Desktop,
        MobileStatusAfter = change.After.Mobile,
        WebStatusAfter = change.After.Web,

        ActivitiesBeforeJson = ActivitySnapshot.Serialize(change.ActivitiesBefore ?? []),
        ActivitiesAfterJson = ActivitySnapshot.Serialize(change.ActivitiesAfter),

        EventTimestampUtc = ctx.ReceivedAtUtc,
        ReceivedAtUtc = ctx.ReceivedAtUtc,
        RawEventJson = ctx.RawJson
    };

    private sealed record PresenceChange(
        DiscordUser User, ulong GuildId, int Status, DeviceStatuses Before, DeviceStatuses After,
        List<ActivitySnapshot>? ActivitiesBefore, List<ActivitySnapshot> ActivitiesAfter)
    {
        public bool IsOffline => Status == (int)DiscordUserStatus.Offline;

        public static PresenceChange From(PresenceUpdatedEventArgs args, PresenceStatusTracker statuses, FrameDetails details)
        {
            // User is null for a user that is not in the cache.
            var user = args.User ?? args.UserAfter;
            var (before, after) = statuses.Observe(user.Id, args.PresenceAfter);
            return new PresenceChange(
                user,
                args.PresenceAfter?.Guild?.Id ?? args.PresenceBefore?.Guild?.Id ?? 0,
                (int)(args.PresenceAfter?.Status ?? DiscordUserStatus.Offline),
                before, after,
                args.PresenceBefore is null ? null : ActivitySnapshot.FromAll(args.PresenceBefore.Activities, details),
                ActivitySnapshot.FromAll(args.PresenceAfter?.Activities, details));
        }
    }
}
