namespace DiscordEventService.Services.Wrapped;

internal readonly record struct TimeRange(DateTime StartUtc, DateTime EndUtc)
{
    public double Seconds => (EndUtc - StartUtc).TotalSeconds;
}

// bot_downtime_intervals as sorted, disjoint windows: while the bot was down it saw no event, so
// no duration may run through one. An interval that is still open ends at the load time.
internal sealed class DowntimeWindows
{
    public static readonly DowntimeWindows None = new([]);

    private readonly TimeRange[] _windows;

    public DowntimeWindows(IEnumerable<TimeRange> ranges)
    {
        List<TimeRange> merged = [];
        foreach (var range in ranges.Where(r => r.EndUtc > r.StartUtc).OrderBy(r => r.StartUtc))
        {
            if (merged.Count > 0 && range.StartUtc <= merged[^1].EndUtc)
            {
                if (range.EndUtc > merged[^1].EndUtc)
                    merged[^1] = merged[^1] with { EndUtc = range.EndUtc };
            }
            else
            {
                merged.Add(range);
            }
        }

        _windows = [.. merged];
    }

    // The windows that end after the instant, in time order. Disjoint and sorted, so their ends
    // are sorted too and a binary search finds the first one.
    public IEnumerable<TimeRange> EndingAfter(DateTime utc)
    {
        int low = 0, high = _windows.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_windows[middle].EndUtc <= utc)
                low = middle + 1;
            else
                high = middle;
        }

        for (var i = low; i < _windows.Length; i++)
            yield return _windows[i];
    }

    // The parts of a segment outside every window. firstPieceOnly: only the part before the first
    // window that touches the segment, and nothing when none does.
    public IEnumerable<TimeRange> Uptime(TimeRange segment, bool firstPieceOnly = false)
    {
        var cursor = segment.StartUtc;
        foreach (var down in EndingAfter(segment.StartUtc))
        {
            if (down.StartUtc >= segment.EndUtc)
                break;

            if (down.StartUtc > cursor)
                yield return new TimeRange(cursor, down.StartUtc);
            if (firstPieceOnly)
                yield break;

            cursor = down.EndUtc;
            if (cursor >= segment.EndUtc)
                yield break;
        }

        if (!firstPieceOnly && cursor < segment.EndUtc)
            yield return new TimeRange(cursor, segment.EndUtc);
    }

    // Where a segment that starts at startUtc must stop: the start of the first window that
    // touches it, or its own end.
    public DateTime CutAtFirst(DateTime startUtc, DateTime endUtc)
    {
        foreach (var down in EndingAfter(startUtc))
            return down.StartUtc >= endUtc ? endUtc : down.StartUtc > startUtc ? down.StartUtc : startUtc;
        return endUtc;
    }
}
