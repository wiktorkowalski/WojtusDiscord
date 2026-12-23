using DiscordEventService.Data.Entities.Events;

namespace DiscordEventService.Infrastructure;

internal static class ReactionEventQueryExtensions
{
    // Added (live) + Backfilled (historical import); Removed/Cleared/EmojiCleared excluded. Backfill imported
    // ~26k Backfilled rows, so filtering to Added alone under-counts reactions ~30x. This is reactions-ever-added,
    // not net-of-removals — fine for the stats views.
    // The weekly backfill writes a Backfilled row for a live reaction that is still on the message, so a
    // Backfilled row counts only when no Added row holds the same reaction. Call it on the whole set.
    public static IQueryable<ReactionEventEntity> WherePresent(this IQueryable<ReactionEventEntity> reactions) =>
        reactions.Where(r =>
            r.EventType == ReactionEventType.Added
            || (r.EventType == ReactionEventType.Backfilled && !reactions.Any(live =>
                live.EventType == ReactionEventType.Added
                && live.MessageDiscordId == r.MessageDiscordId
                && live.UserDiscordId == r.UserDiscordId
                && live.EmoteName == r.EmoteName)));
}
