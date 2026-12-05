using DiscordEventService.Data.Entities.Events;

namespace DiscordEventService.Services.Wrapped;

internal readonly record struct ReactionRow(
    ulong MessageId, ulong UserId, ulong? EmoteId, string EmoteName, bool IsAnimated, ReactionEventType Type, DateTime ReceivedAtUtc);

internal readonly record struct FoldedReaction(ulong MessageId, ulong UserId, WrappedEmote Emote, DateTime? AddedAtUtc);

// reaction_events is a log, and one reaction can be in it several times: the live "Added" row,
// then a "Backfilled" twin from every full backfill that found it still there (the backfill
// only checks for an earlier Backfilled row), and maybe a "Removed" row. The dashboard counts
// rows (ReactionEventQueryExtensions.WherePresent); Wrapped names people, so it replays the log
// and keeps each (message, user, emote) once, and only when the last thing known about it is
// that it is there.
internal static class WrappedReactionFolder
{
    // rows: in ReceivedAtUtc order. A Backfilled row is received when the backfill runs, so the
    // order is the real order of what the bot learned.
    public static List<FoldedReaction> Fold(IEnumerable<ReactionRow> rows)
    {
        Dictionary<(ulong MessageId, ulong UserId, string EmoteKey), State> states = [];
        Dictionary<ulong, List<(ulong MessageId, ulong UserId, string EmoteKey)>> byMessage = [];

        foreach (var row in rows)
        {
            switch (row.Type)
            {
                case ReactionEventType.Cleared:
                    foreach (var key in byMessage.GetValueOrDefault(row.MessageId) ?? [])
                        states[key].Present = false;
                    continue;
                case ReactionEventType.EmojiCleared:
                    var cleared = EmoteKey(row);
                    foreach (var key in byMessage.GetValueOrDefault(row.MessageId) ?? [])
                    {
                        if (key.EmoteKey == cleared)
                            states[key].Present = false;
                    }

                    continue;
            }

            var id = (row.MessageId, row.UserId, EmoteKey(row));
            if (!states.TryGetValue(id, out var state))
            {
                states[id] = state = new State(WrappedEmote.From(row.EmoteName, row.EmoteId, row.IsAnimated));
                if (!byMessage.TryGetValue(row.MessageId, out var keys))
                    byMessage[row.MessageId] = keys = [];
                keys.Add(id);
            }

            switch (row.Type)
            {
                case ReactionEventType.Added:
                    state.Present = true;
                    state.AddedAtUtc = row.ReceivedAtUtc;
                    break;
                case ReactionEventType.Backfilled:
                    state.Present = true;
                    break;
                case ReactionEventType.Removed:
                    state.Present = false;
                    state.AddedAtUtc = null;
                    break;
            }
        }

        return states
            .Where(s => s.Value.Present)
            .Select(s => new FoldedReaction(s.Key.MessageId, s.Key.UserId, s.Value.Emote, s.Value.AddedAtUtc))
            .ToList();
    }

    private static string EmoteKey(ReactionRow row) => WrappedEmote.From(row.EmoteName, row.EmoteId, row.IsAnimated).Key;

    private sealed class State(WrappedEmote emote)
    {
        public WrappedEmote Emote { get; } = emote;
        public bool Present { get; set; }
        public DateTime? AddedAtUtc { get; set; }
    }
}
