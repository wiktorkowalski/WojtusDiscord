using System.Globalization;
using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

// Voice: who sat where, with whom and for how long. Built on one sweep per channel that cuts
// the period into spans with a constant set of people, so "together" is real overlap and never
// two sums compared.
internal sealed class WrappedVoiceStats
{
    // A user counts as a voice user of the period from ten minutes up.
    private const double MinUserSeconds = 600;

    // People have to stay together this long for it to be a gathering, not a walk-through.
    private const double MinGatheringSeconds = 300;

    private static readonly TimeSpan SittingBreak = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SessionBreak = TimeSpan.FromSeconds(60);

    private readonly WrappedSlice _slice;
    private readonly Lazy<Sweep> _sweep;
    private readonly Lazy<Dictionary<ulong, double>> _ranked;
    private readonly Lazy<Dictionary<ulong, List<VoiceInterval>>> _byUser;

    public WrappedVoiceStats(WrappedSlice slice)
    {
        _slice = slice;
        _sweep = new(Build);
        _ranked = new(() => slice.VoiceSeconds.Where(v => v.Value >= MinUserSeconds).ToDictionary(v => v.Key, v => v.Value));
        _byUser = new(() => slice.Voice.GroupBy(v => v.UserId).ToDictionary(g => g.Key, g => g.OrderBy(v => v.StartUtc).ToList()));
    }

    // Seconds per member, for the ones who count as voice users.
    public IReadOnlyDictionary<ulong, double> Ranked => _ranked.Value;

    // Seconds two members spent in the same channel at the same time.
    public double TogetherSeconds(ulong first, ulong second) => _sweep.Value.Together.GetValueOrDefault(Pair(first, second));

    public IEnumerable<KeyValuePair<(ulong First, ulong Second), double>> Pairs => _sweep.Value.Together;

    public VoiceHabits? Habits(ulong userId) => _sweep.Value.Users.GetValueOrDefault(userId);

    public WrappedVoiceDto? Voice(ulong userId)
    {
        var seconds = _slice.VoiceSeconds.GetValueOrDefault(userId);
        if (seconds < 3600 || !_byUser.Value.TryGetValue(userId, out var intervals))
            return null;

        var sweep = _sweep.Value;
        var habits = sweep.Users.GetValueOrDefault(userId) ?? new VoiceHabits();
        var sittings = VoiceTimeline.Sittings(intervals, SittingBreak);
        var longest = sittings.OrderByDescending(s => s.Seconds).ThenBy(s => s.StartUtc).First();
        var channel = intervals.GroupBy(v => HomeOf(v.ChannelId))
            .Select(g => (g.Key, Seconds: g.Sum(v => v.Seconds)))
            .OrderByDescending(c => c.Seconds).ThenBy(c => c.Key).First();

        var partners = Partners(userId);
        var partner = partners.Count > 0 && partners[0].Seconds >= 1800 ? partners[0] : default;
        var mutual = partner.Seconds > 0 && Partners(partner.Other).All(p => p.Seconds <= partner.Seconds);

        double night = 0;
        foreach (var interval in intervals)
        {
            foreach (var (local, part) in ByHour(interval.StartUtc, interval.EndUtc))
            {
                if (local.Hour < 5)
                    night += part;
            }
        }

        return new WrappedVoiceDto(
            WrappedSlice.Hours(seconds),
            _slice.Rank(_ranked.Value, userId),
            _ranked.Value.Count,
            intervals.Select(v => VoiceDay(v.StartUtc)).Distinct().Count(),
            sittings.Count,
            Sitting(userId, longest),
            _slice.ChannelName(channel.Key),
            WrappedSlice.Hours(channel.Seconds),
            partner.Seconds > 0 ? new WrappedPersonValueDto(_slice.Member(partner.Other), WrappedSlice.Hours(partner.Seconds)) : null,
            partner.Seconds > 0 ? WrappedSlice.Share(partner.Seconds, habits.SharedSeconds) : 0,
            mutual,
            WrappedSlice.Hours(habits.SharedSeconds),
            WrappedSlice.Hours(habits.AloneSeconds),
            WrappedSlice.Share(habits.MutedSeconds, habits.SharedSeconds),
            WrappedSlice.Share(habits.DeafenedSeconds, habits.SharedSeconds),
            WrappedSlice.Hours(intervals.Where(v => v.Streaming).Sum(v => v.Seconds)),
            WrappedSlice.Hours(intervals.Where(v => v.Video).Sum(v => v.Seconds)),
            WrappedSlice.Hours(night),
            habits.Opened,
            habits.Closed,
            Math.Round(habits.WaitedSeconds / 60, 1),
            Math.Round(habits.LongestWaitSeconds / 60, 1),
            habits.BiggestGathering,
            WrappedSlice.Hours(_slice.AfkVoice.Where(v => v.UserId == userId).Sum(v => v.Seconds)));
    }

    public WrappedServerVoiceDto? ServerVoice()
    {
        var sweep = _sweep.Value;
        var total = _slice.VoiceSeconds.Values.Sum();
        if (total < 5 * 3600 || _ranked.Value.Count < 2)
            return null;

        var channels = _slice.Voice.GroupBy(v => HomeOf(v.ChannelId))
            .Select(g => (g.Key, Seconds: g.Sum(v => v.Seconds)))
            .Where(c => c.Seconds >= 1800)
            .OrderByDescending(c => c.Seconds).ThenBy(c => c.Key)
            .Take(5)
            .Select(c => new WrappedLabelCountDto(_slice.ChannelName(c.Key), WrappedSlice.Hours(c.Seconds)))
            .ToList();

        // The hours are everybody's; a name goes only to an account that still exists.
        var longest = _byUser.Value
            .Where(u => Named(u.Key))
            .Select(u => (u.Key, Sitting: VoiceTimeline.Sittings(u.Value, SittingBreak).OrderByDescending(s => s.Seconds).First()))
            .OrderByDescending(u => u.Sitting.Seconds).ThenBy(u => u.Key)
            .FirstOrDefault();

        var pair = sweep.Together
            .Where(p => Named(p.Key.First) && Named(p.Key.Second))
            .OrderByDescending(p => p.Value).ThenBy(p => p.Key.First).ThenBy(p => p.Key.Second)
            .FirstOrDefault();
        var gathering = sweep.BiggestGathering;
        return new WrappedServerVoiceDto(
            WrappedSlice.Hours(total),
            _ranked.Value.Count,
            _slice.Top(_ranked.Value, 5, WrappedSlice.Hours),
            channels,
            gathering is null || gathering.Users.Length < 3
                ? null
                : new WrappedGatheringDto(
                    gathering.StartUtc, _slice.ChannelName(HomeOf(gathering.ChannelId)), gathering.Users.Length,
                    [.. gathering.Users.Where(Named).Select(_slice.Member)]),
            longest.Key == 0 ? null : new WrappedPersonValueDto(_slice.Member(longest.Key), WrappedSlice.Hours(longest.Sitting.Seconds)),
            longest.Key == 0 ? null : Sitting(longest.Key, longest.Sitting),
            pair.Value >= 3600
                ? new WrappedPairDto(_slice.Member(pair.Key.First), _slice.Member(pair.Key.Second), 1, 0, 0, 0, WrappedSlice.Hours(pair.Value))
                : null,
            Night(sweep),
            Ritual(sweep));
    }

    private bool Named(ulong userId) => _slice.Data.IsPresentable(userId);

    // Who a member shared a channel with, the most time first: only people a slide can name.
    private List<(ulong Other, double Seconds)> Partners(ulong userId) =>
        [.. _sweep.Value.Together
            .Where(p => p.Key.First == userId || p.Key.Second == userId)
            .Select(p => (Other: p.Key.First == userId ? p.Key.Second : p.Key.First, Seconds: p.Value))
            .Where(p => Named(p.Other))
            .OrderByDescending(p => p.Seconds).ThenBy(p => p.Other)];

    private ulong HomeOf(ulong channelId) => _slice.Data.Channels.TryGetValue(channelId, out var channel) ? channel.HomeId : channelId;

    // A voice evening belongs to the day it started on, also when it ends at four in the morning.
    private static DateOnly VoiceDay(DateTime utc) => DateOnly.FromDateTime(WrappedPeriod.ToLocal(utc).AddHours(-6));

    private static (ulong First, ulong Second) Pair(ulong first, ulong second) => first < second ? (first, second) : (second, first);

    // The Warsaw offset is whole hours, so a UTC hour boundary is a local one too.
    private static IEnumerable<(DateTime Local, double Seconds)> ByHour(DateTime startUtc, DateTime endUtc)
    {
        var cursor = startUtc;
        while (cursor < endUtc)
        {
            var next = new DateTime(cursor.Year, cursor.Month, cursor.Day, cursor.Hour, 0, 0, DateTimeKind.Utc).AddHours(1);
            if (next > endUtc)
                next = endUtc;

            yield return (WrappedPeriod.ToLocal(cursor), (next - cursor).TotalSeconds);
            cursor = next;
        }
    }

    // One sitting with the people who shared the most of it.
    private WrappedSittingDto Sitting(ulong userId, TimeRange sitting)
    {
        Dictionary<ulong, double> company = [];
        foreach (var span in _sweep.Value.Spans)
        {
            if (span.EndUtc <= sitting.StartUtc || span.StartUtc >= sitting.EndUtc || !span.Users.Contains(userId))
                continue;

            var seconds = ((span.EndUtc < sitting.EndUtc ? span.EndUtc : sitting.EndUtc)
                - (span.StartUtc > sitting.StartUtc ? span.StartUtc : sitting.StartUtc)).TotalSeconds;
            foreach (var other in span.Users)
            {
                if (other != userId)
                    company[other] = company.GetValueOrDefault(other) + seconds;
            }
        }

        return new WrappedSittingDto(
            sitting.StartUtc,
            sitting.EndUtc,
            WrappedSlice.Hours(sitting.Seconds),
            [.. company.Where(c => c.Value >= 600 && Named(c.Key)).OrderByDescending(c => c.Value).ThenBy(c => c.Key).Take(5).Select(c => _slice.Member(c.Key))]);
    }

    // The evening with the most person-hours, as lanes: who came when and who stayed to the end.
    private WrappedVoiceNightDto? Night(Sweep sweep)
    {
        var best = sweep.Spans.GroupBy(s => VoiceDay(s.StartUtc))
            .Select(g => (Spans: g.ToList(), PersonSeconds: g.Sum(s => s.Seconds * s.Users.Length), People: g.SelectMany(s => s.Users).Distinct().Count()))
            .Where(n => n.People >= 3 && n.PersonSeconds >= 3 * 3600)
            .OrderByDescending(n => n.PersonSeconds)
            .ThenBy(n => n.Spans[0].StartUtc)
            .FirstOrDefault();
        if (best.Spans is null)
            return null;

        var start = best.Spans.Min(s => s.StartUtc);
        var end = best.Spans.Max(s => s.EndUtc);
        var everybody = best.Spans
            .SelectMany(s => s.Users.Select(u => (User: u, Range: new TimeRange(s.StartUtc, s.EndUtc))))
            .GroupBy(l => l.User)
            .Select(g => (User: g.Key, Ranges: Merge(g.Select(l => l.Range))))
            .ToList();

        // The most people at once, whatever the channel: everybody counts, also who gets no lane.
        var peak = 0;
        var present = 0;
        foreach (var (_, delta) in everybody
            .SelectMany(l => l.Ranges.SelectMany(r => new[] { (At: r.StartUtc, Delta: 1), (At: r.EndUtc, Delta: -1) }))
            .OrderBy(e => e.At).ThenBy(e => e.Delta))
        {
            present += delta;
            peak = Math.Max(peak, present);
        }

        var lanes = everybody
            .Where(l => Named(l.User))
            .OrderByDescending(l => l.Ranges.Sum(r => r.Seconds))
            .ThenBy(l => l.User)
            .Take(12)
            .OrderBy(l => l.Ranges[0].StartUtc)
            .ThenBy(l => l.User)
            .ToList();

        return new WrappedVoiceNightDto(
            start,
            end,
            WrappedSlice.Hours(best.PersonSeconds),
            peak,
            [.. lanes.Select(l => new WrappedVoiceLaneDto(
                _slice.Member(l.User),
                [.. l.Ranges.SelectMany(r => new[] { Minutes(r.StartUtc - start), Minutes(r.EndUtc - start) })]))]);
    }

    private static double Minutes(TimeSpan span) => Math.Round(span.TotalMinutes, 1);

    private static List<TimeRange> Merge(IEnumerable<TimeRange> ranges)
    {
        List<TimeRange> merged = [];
        foreach (var range in ranges.OrderBy(r => r.StartUtc))
        {
            if (merged.Count > 0 && range.StartUtc - merged[^1].EndUtc <= SessionBreak)
            {
                if (range.EndUtc > merged[^1].EndUtc)
                    merged[^1] = merged[^1] with { EndUtc = range.EndUtc };
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    // The hour of the week that most often has people talking: the server's standing appointment.
    private WrappedRitualDto? Ritual(Sweep sweep)
    {
        Dictionary<(int Week, int Weekday, int Hour), Dictionary<ulong, double>> cells = [];
        foreach (var span in sweep.Spans)
        {
            if (span.Users.Length < 2)
                continue;

            foreach (var (local, seconds) in ByHour(span.StartUtc, span.EndUtc))
            {
                var key = ((ISOWeek.GetYear(local) * 100) + ISOWeek.GetWeekOfYear(local), ((int)local.DayOfWeek + 6) % 7, local.Hour);
                if (!cells.TryGetValue(key, out var people))
                    cells[key] = people = [];
                foreach (var user in span.Users)
                    people[user] = people.GetValueOrDefault(user) + seconds;
            }
        }

        // Fifteen minutes with company in the hour make the hour count for that week.
        var hits = cells.Where(c => c.Value.Values.Max() >= 900).ToList();
        if (hits.Count == 0)
            return null;

        var slot = hits.GroupBy(c => (c.Key.Weekday, c.Key.Hour))
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Sum(c => c.Value.Values.Sum()))
            .ThenBy(g => g.Key.Weekday).ThenBy(g => g.Key.Hour)
            .First();
        var first = sweep.Spans.Min(s => s.StartUtc);
        var weeks = Math.Max(1, (int)Math.Ceiling((_slice.Period.ToUtc - first).TotalDays / 7));
        if (slot.Count() < 4 || slot.Count() < 0.3 * weeks)
            return null;

        var regulars = slot
            .SelectMany(c => c.Value.Where(p => p.Value >= 600 && Named(p.Key)).Select(p => p.Key))
            .GroupBy(u => u)
            .Where(g => g.Count() >= 0.5 * slot.Count())
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Take(5)
            .Select(g => _slice.Member(g.Key))
            .ToList();
        return new WrappedRitualDto(slot.Key.Weekday, slot.Key.Hour, slot.Count(), weeks, regulars);
    }

    private Sweep Build()
    {
        var sweep = new Sweep();
        foreach (var channel in _slice.Voice.GroupBy(v => v.ChannelId))
        {
            List<(DateTime At, bool Enter, VoiceInterval Interval)> events = [];
            foreach (var interval in channel)
            {
                events.Add((interval.StartUtc, true, interval));
                events.Add((interval.EndUtc, false, interval));
            }

            // A leave before an enter at the same instant: a mute toggle must not look like a gap.
            events.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Enter.CompareTo(b.Enter));

            Dictionary<ulong, VoiceInterval> present = [];
            List<VoiceSpan> spans = [];
            DateTime cursor = default;
            foreach (var (at, enter, interval) in events)
            {
                if (at > cursor && present.Count > 0)
                    spans.Add(new VoiceSpan(channel.Key, cursor, at, [.. present.Values.OrderBy(v => v.UserId)]));

                cursor = at;
                if (enter)
                    present[interval.UserId] = interval;
                else if (present.TryGetValue(interval.UserId, out var current) && current == interval)
                    present.Remove(interval.UserId);
            }

            sweep.Spans.AddRange(spans);
            Tally(sweep, spans);
        }

        sweep.Spans.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
        return sweep;
    }

    // Shared and alone time, pairs, and per channel session who opened it, who waited and who closed it.
    private static void Tally(Sweep sweep, List<VoiceSpan> spans)
    {
        VoiceHabits Of(ulong userId)
        {
            if (!sweep.Users.TryGetValue(userId, out var habits))
                sweep.Users[userId] = habits = new VoiceHabits();
            return habits;
        }

        foreach (var span in spans)
        {
            foreach (var state in span.States)
            {
                var habits = Of(state.UserId);
                if (span.Users.Length < 2)
                {
                    habits.AloneSeconds += span.Seconds;
                    continue;
                }

                habits.SharedSeconds += span.Seconds;
                if (state.Muted) habits.MutedSeconds += span.Seconds;
                if (state.Deafened) habits.DeafenedSeconds += span.Seconds;
            }

            for (var i = 0; i < span.Users.Length; i++)
            {
                for (var j = i + 1; j < span.Users.Length; j++)
                {
                    var key = (span.Users[i], span.Users[j]);
                    sweep.Together[key] = sweep.Together.GetValueOrDefault(key) + span.Seconds;
                }
            }
        }

        var start = 0;
        for (var i = 1; i <= spans.Count; i++)
        {
            if (i < spans.Count && spans[i].StartUtc - spans[i - 1].EndUtc <= SessionBreak)
                continue;

            Session(sweep, spans, start, i, Of);
            start = i;
        }
    }

    private static void Session(Sweep sweep, List<VoiceSpan> spans, int from, int to, Func<ulong, VoiceHabits> of)
    {
        var company = -1;
        for (var i = from; i < to && company < 0; i++)
        {
            if (spans[i].Users.Length >= 2)
                company = i;
        }

        if (company < 0)
            return;

        // Whoever sat alone until somebody came opened the channel; the last one left closed it.
        if (company > from && spans[from].Users.Length == 1)
        {
            var habits = of(spans[from].Users[0]);
            var waited = (spans[company].StartUtc - spans[from].StartUtc).TotalSeconds;
            habits.Opened++;
            habits.WaitedSeconds += waited;
            habits.LongestWaitSeconds = Math.Max(habits.LongestWaitSeconds, waited);
        }

        if (spans[to - 1].Users.Length == 1)
            of(spans[to - 1].Users[0]).Closed++;

        for (var i = from; i < to; i++)
        {
            var size = spans[i].Users.Length;
            if (size < 2)
                continue;

            // How long at least this many people stayed around this span.
            var seconds = spans[i].Seconds;
            for (var j = i - 1; j >= from && spans[j].Users.Length >= size; j--) seconds += spans[j].Seconds;
            for (var j = i + 1; j < to && spans[j].Users.Length >= size; j++) seconds += spans[j].Seconds;
            if (seconds < MinGatheringSeconds)
                continue;

            foreach (var user in spans[i].Users)
            {
                var habits = of(user);
                habits.BiggestGathering = Math.Max(habits.BiggestGathering, size);
            }

            if (sweep.BiggestGathering is null || size > sweep.BiggestGathering.Users.Length
                || (size == sweep.BiggestGathering.Users.Length && spans[i].StartUtc < sweep.BiggestGathering.StartUtc))
                sweep.BiggestGathering = spans[i];
        }
    }

    // What one member does on voice, beyond the hours.
    internal sealed class VoiceHabits
    {
        public double SharedSeconds { get; set; }
        public double AloneSeconds { get; set; }
        public double MutedSeconds { get; set; }
        public double DeafenedSeconds { get; set; }
        public int Opened { get; set; }
        public int Closed { get; set; }
        public double WaitedSeconds { get; set; }
        public double LongestWaitSeconds { get; set; }
        public int BiggestGathering { get; set; }
    }

    // A stretch of one channel with nobody coming, leaving or toggling anything.
    private sealed class VoiceSpan(ulong channelId, DateTime startUtc, DateTime endUtc, VoiceInterval[] states)
    {
        public ulong ChannelId { get; } = channelId;
        public DateTime StartUtc { get; } = startUtc;
        public DateTime EndUtc { get; } = endUtc;
        public VoiceInterval[] States { get; } = states;
        public ulong[] Users { get; } = [.. states.Select(s => s.UserId)];
        public double Seconds => (EndUtc - StartUtc).TotalSeconds;
    }

    private sealed class Sweep
    {
        public List<VoiceSpan> Spans { get; } = [];
        public Dictionary<(ulong First, ulong Second), double> Together { get; } = [];
        public Dictionary<ulong, VoiceHabits> Users { get; } = [];
        public VoiceSpan? BiggestGathering { get; set; }
    }
}
