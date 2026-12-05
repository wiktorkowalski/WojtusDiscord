namespace DiscordEventService.Services.Wrapped;

internal readonly record struct VoiceEvent(
    ulong UserId, DateTime AtUtc, ulong? ChannelBefore, ulong? ChannelAfter, bool Muted, bool Deafened, bool Streaming, bool Video);

// Turns voice_state_events into time spent in a channel. An event holds the state after it, so
// the time to the user's next event is one segment in that state, as in StatsController. Two
// differences, both because Wrapped shows one person's longest call and who sat with whom, not
// only sums:
// - The segment is cut around bot downtime instead of having the overlap subtracted, so every
//   interval is real clock time and the intervals of two people can be compared.
// - The next event says where the user was before it. When that is not the channel of this
//   segment, a move or a leave happened unseen (a deploy gap is enough). The segment then counts
//   only up to the first downtime inside it, and not at all when there is none: the bot cannot
//   know how long the user stayed. Without this one missed "leave" becomes days of voice time.
// The last event of a user who is still in a channel opens a segment with no end; it is left out.
internal static class VoiceTimeline
{
    public static List<VoiceInterval> Build(IEnumerable<VoiceEvent> events, DowntimeWindows downtime)
    {
        List<VoiceInterval> intervals = [];
        foreach (var user in events.GroupBy(e => e.UserId))
        {
            var ordered = user.OrderBy(e => e.AtUtc).ToList();
            for (var i = 0; i < ordered.Count - 1; i++)
            {
                var current = ordered[i];
                var next = ordered[i + 1];
                if (current.ChannelAfter is not { } channel || next.AtUtc <= current.AtUtc)
                    continue;

                var leftUnseen = next.ChannelBefore != channel;
                foreach (var piece in downtime.Uptime(new TimeRange(current.AtUtc, next.AtUtc), firstPieceOnly: leftUnseen))
                {
                    intervals.Add(new VoiceInterval(
                        current.UserId, channel, piece.StartUtc, piece.EndUtc,
                        current.Muted, current.Deafened, current.Streaming, current.Video));
                }
            }
        }

        return intervals;
    }

    // One user's intervals with breaks of at most maxBreak joined: one sitting, whatever the
    // channel moves, the mute toggles or a deploy in the middle.
    public static List<TimeRange> Sittings(IEnumerable<VoiceInterval> userIntervals, TimeSpan maxBreak)
    {
        List<TimeRange> sittings = [];
        foreach (var interval in userIntervals.OrderBy(i => i.StartUtc))
        {
            if (sittings.Count > 0 && interval.StartUtc - sittings[^1].EndUtc <= maxBreak)
            {
                if (interval.EndUtc > sittings[^1].EndUtc)
                    sittings[^1] = sittings[^1] with { EndUtc = interval.EndUtc };
            }
            else
            {
                sittings.Add(new TimeRange(interval.StartUtc, interval.EndUtc));
            }
        }

        return sittings;
    }
}
