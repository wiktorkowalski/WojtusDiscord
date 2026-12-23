using System.Globalization;
using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

// Counts, calendar and history: everything that needs only who wrote when and where.
// A method with a nullable user id answers for the whole server when it is null.
internal sealed class WrappedMessageStats
{
    private static readonly int[] PersonalMilestones = [1, 100, 250, 500, 1000, 2500, 5000, 10000, 25000];

    private readonly WrappedSlice _slice;
    private readonly WrappedDataset _data;
    private readonly Dictionary<ulong, double> _counts;
    private readonly int[] _serverBuckets;
    private readonly Lazy<Dictionary<string, RecordValue>> _allTimeRecords;
    private readonly Lazy<Dictionary<string, RecordValue>> _periodRecords;
    private readonly Lazy<Dictionary<ulong, DateTime>> _tenureStart;

    public WrappedMessageStats(WrappedSlice slice)
    {
        _slice = slice;
        _data = slice.Data;
        _counts = slice.ByAuthor.ToDictionary(p => p.Key, p => (double)p.Value.Count);
        _serverBuckets = Buckets(slice.Messages);
        _allTimeRecords = new(() => ComputeRecords(_data.Messages, _data.Reactions));
        _periodRecords = new(() => ComputeRecords(slice.Messages, slice.Reactions));
        _tenureStart = new(() => _data.MessagesByAuthor.ToDictionary(
            p => p.Key,
            p => _data.Users.TryGetValue(p.Key, out var user) && user.JoinedAtUtc is { } joined && joined < p.Value[0].CreatedAtUtc
                ? joined
                : p.Value[0].CreatedAtUtc));
    }

    private enum Bucket
    {
        Night,
        Work,
        Weekend,
        Evening,
        Rest,
    }

    public IReadOnlyDictionary<ulong, double> Counts => _counts;

    public WrappedVolumeDto? Volume(ulong userId)
    {
        var messages = _slice.Of(userId);
        if (messages.Count == 0)
            return null;

        return new WrappedVolumeDto(
            messages.Count,
            _slice.Rank(_counts, userId),
            _counts.Count,
            Share(messages.Count, _slice.Messages.Count),
            messages.Sum(m => m.Text.Tokens.Length),
            messages.Sum(m => m.IsDeleted ? 0 : m.Content.Length),
            messages.Select(m => m.Day).Distinct().Count(),
            messages.Count(m => m.ReplyToId is not null),
            messages.Count(m => m.HasAttachments),
            messages.Count(m => m.Text.HasLink),
            messages.Count(m => m.Text.Plain.EndsWith('?')),
            PreviousMessages()?.Count(m => m.AuthorId == userId));
    }

    public WrappedServerVolumeDto ServerVolume()
    {
        var previous = PreviousMessages();
        return new WrappedServerVolumeDto(
            _slice.Messages.Count,
            _counts.Count,
            _slice.Messages.Sum(m => m.Text.Tokens.Length),
            _slice.Messages.Select(m => m.Day).Distinct().Count(),
            _slice.Messages.Select(m => m.ChannelId).Distinct().Count(),
            _slice.Reactions.Count(r => !r.IsSelf),
            WrappedSlice.Hours(_slice.Voice.Sum(v => v.Seconds)),
            previous?.Count,
            previous?.Select(m => m.AuthorId).Distinct().Count());
    }

    // The year before, cut to the same part of the year when this one is still running, so a
    // December preview is not compared with twelve full months.
    private List<WrappedMessage>? PreviousMessages()
    {
        if (_slice.Period.Year is not { } year || year <= _data.FirstYear)
            return null;

        var previous = WrappedPeriod.ForYear(year - 1, _data.LoadedAtUtc);
        var to = _slice.Period.IsComplete ? previous.ToUtc : previous.FromUtc + (_slice.Period.ToUtc - _slice.Period.FromUtc);
        return WrappedSlice.Between(_data.Messages, previous.FromUtc, to);
    }

    public WrappedHistoryDto? History(ulong? userId)
    {
        var own = userId is { } id ? _data.AllOf(id) : _data.Messages;
        if (own.Count == 0 || _data.LastYear == _data.FirstYear)
            return null;

        var ownByYear = own.GroupBy(m => m.Local.Year).ToDictionary(g => g.Key, g => g.Count());
        var serverByYear = _data.Messages.GroupBy(m => m.Local.Year).ToDictionary(g => g.Key, g => g.ToList());
        var completed = serverByYear.Where(p => p.Key < _data.LastYear).Select(p => (double)p.Value.Count).Order().ToList();
        var median = completed.Count == 0 ? 0 : completed[completed.Count / 2];
        var max = serverByYear.Values.Max(v => v.Count);

        List<WrappedHistoryYearDto> years = [];
        for (var year = _data.FirstYear; year <= _data.LastYear; year++)
        {
            var server = serverByYear.GetValueOrDefault(year) ?? [];
            if (userId is not null)
            {
                years.Add(new WrappedHistoryYearDto(
                    year, ownByYear.GetValueOrDefault(year), server.Count, server.Select(m => m.AuthorId).Distinct().Count(),
                    null, null, null, null, 0));
                continue;
            }

            var before = serverByYear.GetValueOrDefault(year - 1)?.Count ?? 0;
            string label;
            if (year == _data.FirstYear) label = "origins";
            else if (server.Count == max) label = "golden";
            else if (year == _data.LastYear) label = "era";
            else if (server.Count < 0.25 * median) label = "drought";
            else if (before > 0 && server.Count >= 1.5 * before && before < median) label = "revival";
            else if (before > 0 && server.Count <= 0.6 * before) label = "hangover";
            else label = "era";

            var topAuthor = server.Where(m => _data.IsPresentable(m.AuthorId))
                .GroupBy(m => m.AuthorId).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault();
            var topChannel = server.GroupBy(m => m.ChannelId).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault();
            var period = WrappedPeriod.ForYear(year, _data.LoadedAtUtc);
            var emotes = _data.Reactions.Where(r => period.Contains(r.Message.CreatedAtUtc)).ToList();
            var topEmote = emotes.Count < 50
                ? null
                : emotes.GroupBy(r => r.Emote.Key).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().First().Emote;

            years.Add(new WrappedHistoryYearDto(
                year, server.Count, server.Count, server.Select(m => m.AuthorId).Distinct().Count(), label,
                topAuthor is null ? null : _slice.Member(topAuthor.Key),
                topChannel is null ? null : _slice.ChannelName(topChannel.Key),
                topEmote is null ? null : WrappedSlice.Emote(topEmote),
                Share(server.Count(m => m.Local.Hour < 5), server.Count)));
        }

        var (verdict, verdictYear) = Verdict(years);
        var allTime = _data.MessagesByAuthor.ToDictionary(p => p.Key, p => (double)p.Value.Count);
        return new WrappedHistoryDto(years, verdict, verdictYear, own.Count, userId is { } u ? _slice.Rank(allTime, u) : 0);
    }

    // What this year is against the others, picked so that there is something to be proud of.
    private (string Verdict, int? Year) Verdict(List<WrappedHistoryYearDto> years)
    {
        var peak = years.OrderByDescending(y => y.Messages).ThenBy(y => y.Year).First();
        if (_slice.Period.Year is not { } year)
            return ("peak", peak.Year);

        var current = years.FirstOrDefault(y => y.Year == year);
        if (current is null || current.Messages == 0)
            return ("steady", null);

        var earlier = years.Where(y => y.Year < year && y.Messages > 0).ToList();
        if (earlier.Count == 0)
            return ("debut", null);

        var others = years.Where(y => y.Year != year && y.Messages > 0).ToList();
        if (others.All(y => y.Messages < current.Messages))
            return ("record", earlier.OrderByDescending(y => y.Messages).ThenBy(y => y.Year).First().Year);

        var lastBetter = years.Where(y => y.Year < year && y.Messages >= current.Messages).Select(y => (int?)y.Year).Max();
        if (lastBetter is { } better && year - better >= 3)
            return ("bestSince", better);

        return ("peak", peak.Year);
    }

    public WrappedMonthsDto? Months(ulong? userId)
    {
        if (_slice.Period.Year is null)
            return null;

        var own = userId is { } id ? _slice.Of(id) : _slice.Messages;
        if (own.Count == 0)
            return null;

        var counts = new int[12];
        var server = new int[12];
        foreach (var message in own) counts[message.Local.Month - 1]++;
        foreach (var message in _slice.Messages) server[message.Local.Month - 1]++;

        // The best month is the tallest bar. Its share is of the whole year for the server, and of
        // everything the server wrote that month for a member.
        var best = Array.IndexOf(counts, counts.Max());
        var bestShare = userId is null ? Share(counts[best], own.Count) : Share(counts[best], server[best]);

        var busiest = own.GroupBy(m => m.Day).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
        return new WrappedMonthsDto(counts, server, best + 1, bestShare, WrappedSlice.DayStamp(busiest.Key), busiest.Count());
    }

    public WrappedRhythmDto? Rhythm(ulong? userId)
    {
        var own = userId is { } id ? _slice.Of(id) : _slice.Messages;
        if (own.Count < 20)
            return null;

        var heatmap = new int[7 * 24];
        var hours = new int[24];
        var weekdays = new int[7];
        double sin = 0, cos = 0;
        WrappedMessage? latestNight = null;
        foreach (var message in own)
        {
            var weekday = ((int)message.Local.DayOfWeek + 6) % 7;
            heatmap[(weekday * 24) + message.Local.Hour]++;
            hours[message.Local.Hour]++;
            weekdays[weekday]++;

            var angle = 2 * Math.PI * (message.Local.Hour + (message.Local.Minute / 60.0)) / 24;
            sin += Math.Sin(angle);
            cos += Math.Cos(angle);

            if (message.Local.Hour < 5 && (latestNight is null || message.Local.TimeOfDay > latestNight.Local.TimeOfDay))
                latestNight = message;
        }

        var buckets = Buckets(own);
        var (label, labelBucket) = RhythmLabel(buckets, own.Count);

        // "everywhere" has no bucket: its share is how much of the clock the member covers.
        var labelShare = labelBucket is { } named ? Share(buckets[(int)named], own.Count) : Share(hours.Count(h => h > 0), 24);
        var serverShare = labelBucket is { } bucket ? Share(_serverBuckets[(int)bucket], _slice.Messages.Count) : 0;
        var labelLift = userId is null || serverShare <= 0 ? 1 : labelShare / serverShare;

        var mean = Math.Atan2(sin, cos) * 24 / (2 * Math.PI);
        return new WrappedRhythmDto(
            heatmap,
            Array.IndexOf(hours, hours.Max()),
            Array.IndexOf(weekdays, weekdays.Max()),
            label,
            labelShare,
            Math.Round(labelLift, 2),
            Share(buckets[(int)Bucket.Night], own.Count),
            Share(buckets[(int)Bucket.Work], own.Count),
            Math.Round(mean < 0 ? mean + 24 : mean, 2),
            latestNight is null ? null : WrappedSlice.LocalStamp(latestNight.CreatedAtUtc));
    }

    // The part of the week that stands out in somebody's own messages. Each part is measured
    // against its share of the clock, not against the server: the people who write the most are
    // the server's average, and next to it they would have no rhythm at all. The night is the
    // exception: everybody sleeps, so an eighth of the messages between midnight and five is a habit.
    private static (string Label, Bucket? Bucket) RhythmLabel(int[] buckets, int total)
    {
        if (buckets[(int)Bucket.Night] >= 0.12 * total)
            return ("night", Bucket.Night);

        // Hours of the week in each part: Mon-Fri 8-16, Sat-Sun 5-24, Mon-Fri 18-24.
        (Bucket Bucket, string Label, double Hours)[] parts =
        [
            (Bucket.Work, "work", 40),
            (Bucket.Weekend, "weekend", 38),
            (Bucket.Evening, "evening", 30),
        ];
        var best = parts
            .Select(p => (p.Bucket, p.Label, Lift: buckets[(int)p.Bucket] / (double)total / (p.Hours / 168)))
            .OrderByDescending(p => p.Lift)
            .First();
        return best.Lift >= 1.4 ? (best.Label, best.Bucket) : ("everywhere", null);
    }

    private static int[] Buckets(IEnumerable<WrappedMessage> messages)
    {
        var buckets = new int[5];
        foreach (var message in messages)
            buckets[(int)BucketOf(message.Local)]++;
        return buckets;
    }

    private static Bucket BucketOf(DateTime local)
    {
        var weekend = local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        if (local.Hour < 5) return Bucket.Night;
        if (!weekend && local.Hour is >= 8 and < 16) return Bucket.Work;
        if (weekend) return Bucket.Weekend;
        return local.Hour >= 18 ? Bucket.Evening : Bucket.Rest;
    }

    public WrappedStreakDto? Streak(ulong userId)
    {
        var messages = _slice.Of(userId);
        if (messages.Count == 0)
            return null;

        var days = messages.Select(m => m.Day).Distinct().Order().ToList();
        var (start, length) = LongestRun(days);
        var weeks = messages.Select(m => (ISOWeek.GetYear(m.Local), ISOWeek.GetWeekOfYear(m.Local))).Distinct().Count();
        var first = _slice.Period.IsAllTime ? _data.Messages[0].CreatedAtUtc : _slice.Period.FromUtc;

        // The longest silence that ended in this period: a comeback, shown as a return.
        int? gapDays = null;
        string? comeback = null;
        var all = _data.AllOf(userId);
        for (var i = 1; i < all.Count; i++)
        {
            if (!_slice.Period.Contains(all[i].CreatedAtUtc))
                continue;

            var gap = (int)(all[i].CreatedAtUtc - all[i - 1].CreatedAtUtc).TotalDays;
            if (gap >= 30 && gap > (gapDays ?? 0))
                (gapDays, comeback) = (gap, WrappedSlice.LocalStamp(all[i].CreatedAtUtc));
        }

        return new WrappedStreakDto(
            length,
            WrappedSlice.DayStamp(start),
            WrappedSlice.DayStamp(start.AddDays(length - 1)),
            days.Count,
            weeks,
            // Calendar weeks, like the active ones: a year touches 53 of them.
            ((Monday(_slice.Period.ToUtc.AddTicks(-1)).DayNumber - Monday(first).DayNumber) / 7) + 1,
            gapDays,
            comeback);
    }

    private static DateOnly Monday(DateTime utc)
    {
        var day = DateOnly.FromDateTime(WrappedPeriod.ToLocal(utc));
        return day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
    }

    private static (DateOnly Start, int Length) LongestRun(List<DateOnly> sortedDays)
    {
        var bestStart = sortedDays[0];
        var bestLength = 1;
        var start = sortedDays[0];
        var length = 1;
        for (var i = 1; i < sortedDays.Count; i++)
        {
            if (sortedDays[i] == sortedDays[i - 1].AddDays(1))
            {
                length++;
            }
            else
            {
                start = sortedDays[i];
                length = 1;
            }

            if (length > bestLength)
                (bestStart, bestLength) = (start, length);
        }

        return (bestStart, bestLength);
    }

    public IReadOnlyList<WrappedChannelStatDto> Channels(ulong? userId)
    {
        var own = userId is { } id ? _slice.Of(id) : _slice.Messages;
        var totals = _slice.Messages.GroupBy(m => m.ChannelId).ToDictionary(g => g.Key, g => g.Count());
        return [.. own.GroupBy(m => m.ChannelId)
            .Select(g => new WrappedChannelStatDto(
                g.Key, _slice.ChannelName(g.Key), _data.Channels.TryGetValue(g.Key, out var channel) && channel.IsVoice,
                g.Count(), Share(g.Count(), own.Count), Share(g.Count(), totals[g.Key])))
            .OrderByDescending(c => c.Messages)
            .ThenBy(c => c.Id)
            .Take(6)];
    }

    public WrappedTenureDto Tenure(ulong userId)
    {
        var all = _data.AllOf(userId);
        var user = _data.Users.GetValueOrDefault(userId);
        var starts = _tenureStart.Value;
        var rank = starts.TryGetValue(userId, out var own) ? 1 + starts.Values.Count(s => s < own) : 0;
        var cohortYear = WrappedPeriod.ToLocal(all.Count > 0 ? all[0].CreatedAtUtc : user?.JoinedAtUtc ?? _data.LoadedAtUtc).Year;

        var cohort = _data.MessagesByAuthor
            .Where(p => p.Key != userId && p.Value[0].Local.Year == cohortYear && _data.IsPresentable(p.Key))
            .OrderByDescending(p => p.Value.Count)
            .ThenBy(p => p.Key)
            .Take(6)
            .Select(p => _slice.Member(p.Key))
            .ToList();

        // The first thing they said that can still be shown: not deleted, some text, not a wall.
        var first = all.Take(25).FirstOrDefault(m => _slice.Quotable(m) && m.Text.Plain.Length is >= 2 and <= 200 && !m.Text.HasMention);
        return new WrappedTenureDto(
            all.Count > 0 ? all[0].CreatedAtUtc : null,
            user?.JoinedAtUtc,
            WrappedDatasetLoader.SnowflakeTime(userId),
            rank,
            starts.Count,
            cohortYear,
            cohort,
            first is null ? null : _slice.Quote(first));
    }

    // Round numbers of the whole server (userId null) or of one member, reached in the period.
    public WrappedMilestonesDto? Milestones(ulong? userId)
    {
        var all = userId is { } id ? _data.AllOf(id) : _data.Messages;
        var total = CountBefore(all, _slice.Period.ToUtc);
        if (total == 0)
            return null;

        var thresholds = userId is null
            ? [.. new[] { 1, 1000 }.Concat(Enumerable.Range(1, (all.Count / 5000) + 1).Select(i => i * 5000))]
            : PersonalMilestones;

        var reached = thresholds
            .Where(t => t <= total && _slice.Period.Contains(all[t - 1].CreatedAtUtc))
            .Select(t => all[t - 1])
            .Zip(thresholds.Where(t => t <= total && _slice.Period.Contains(all[t - 1].CreatedAtUtc)))
            .Select(p => new WrappedMilestoneDto(
                p.Second, p.First.CreatedAtUtc, _slice.Member(p.First.AuthorId),
                p.First.Text.Plain.Length is >= 1 and <= 200 ? _slice.Quote(p.First) : null))
            .ToList();

        var next = thresholds.FirstOrDefault(t => t > total);
        if (next == 0)
            next = ((total / 5000) + 1) * 5000;

        // A forecast only makes sense for a period that is still running.
        DateTime? estimate = null;
        if (!_slice.Period.IsComplete)
        {
            var lastYear = all.Count - CountBefore(all, _data.LoadedAtUtc.AddDays(-365));
            if (lastYear >= 20)
            {
                var days = (next - total) / (lastYear / 365.0);
                if (days <= 365 * 3)
                    estimate = _data.LoadedAtUtc.AddDays(days);
            }
        }

        if (reached.Count == 0 && estimate is null)
            return null;

        return new WrappedMilestonesDto(reached, total, next, estimate);
    }

    private static int CountBefore(IReadOnlyList<WrappedMessage> sorted, DateTime utc)
    {
        int low = 0, high = sorted.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (sorted[middle].CreatedAtUtc < utc)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    private sealed record RecordValue(int Value, string? Local, DateTime AtUtc, ulong? UserId);

    // The all-time bests of the server, each with the best of this period next to it; IsNew when
    // the all-time record was set in the period.
    public IReadOnlyList<WrappedRecordDto> ServerRecords()
    {
        var floors = new Dictionary<string, int>
        {
            ["hour"] = 15,
            ["day"] = 40,
            ["turnout"] = 4,
            ["streak"] = 4,
            ["reactors"] = 4,
            ["season"] = 100,
            ["flood"] = 25,
        };
        return Records(_allTimeRecords.Value, _periodRecords.Value, floors);
    }

    public IReadOnlyList<WrappedRecordDto> PersonalRecords(ulong userId)
    {
        var all = _data.AllOf(userId);
        if (all.Count < 30)
            return [];

        var floors = new Dictionary<string, int> { ["hour"] = 10, ["day"] = 20, ["streak"] = 3 };
        return Records(ComputeRecords(all, []), ComputeRecords(_slice.Of(userId), []), floors);
    }

    private List<WrappedRecordDto> Records(
        Dictionary<string, RecordValue> allTime, Dictionary<string, RecordValue> period, Dictionary<string, int> floors)
    {
        List<WrappedRecordDto> records = [];
        foreach (var (kind, floor) in floors)
        {
            if (!allTime.TryGetValue(kind, out var record) || record.Value < floor)
                continue;

            records.Add(new WrappedRecordDto(
                kind,
                record.Value,
                record.Local,
                record.UserId is { } id ? _slice.Member(id) : null,
                !_slice.Period.IsAllTime && _slice.Period.Contains(record.AtUtc),
                _slice.Period.IsAllTime ? null : period.GetValueOrDefault(kind)?.Value));
        }

        return records;
    }

    // The records of the clock and the calendar count every message. The ones with a name on them
    // (a flood, a season, the most people under one message) are for accounts that still exist.
    private Dictionary<string, RecordValue> ComputeRecords(IReadOnlyList<WrappedMessage> messages, IReadOnlyList<WrappedReaction> reactions)
    {
        Dictionary<string, RecordValue> records = [];
        if (messages.Count == 0)
            return records;

        var hour = messages
            .GroupBy(m => new DateTime(m.Local.Year, m.Local.Month, m.Local.Day, m.Local.Hour, 0, 0, DateTimeKind.Unspecified))
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
        records["hour"] = new RecordValue(
            hour.Count(), hour.Key.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture), hour.First().CreatedAtUtc, null);

        var byDay = messages.GroupBy(m => m.Day).ToList();
        var day = byDay.OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
        records["day"] = new RecordValue(day.Count(), WrappedSlice.DayStamp(day.Key), day.First().CreatedAtUtc, null);

        var turnout = byDay
            .Select(g => (g.Key, People: g.Select(m => m.AuthorId).Distinct().Count(), At: g.First().CreatedAtUtc))
            .OrderByDescending(d => d.People).ThenBy(d => d.Key).First();
        records["turnout"] = new RecordValue(turnout.People, WrappedSlice.DayStamp(turnout.Key), turnout.At, null);

        var days = byDay.Select(g => g.Key).Order().ToList();
        var (start, length) = LongestRun(days);
        var streakEnd = byDay.First(g => g.Key == start.AddDays(length - 1)).First().CreatedAtUtc;
        records["streak"] = new RecordValue(length, WrappedSlice.DayStamp(start), streakEnd, null);

        var named = messages.Where(m => _data.IsPresentable(m.AuthorId)).ToList();
        if (named.Count > 0)
        {
            var flood = named.GroupBy(m => (m.AuthorId, m.Day))
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Day).ThenBy(g => g.Key.AuthorId).First();
            records["flood"] = new RecordValue(flood.Count(), WrappedSlice.DayStamp(flood.Key.Day), flood.First().CreatedAtUtc, flood.Key.AuthorId);

            var season = named.GroupBy(m => (m.AuthorId, m.Local.Year))
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Year).ThenBy(g => g.Key.AuthorId).First();
            records["season"] = new RecordValue(
                season.Count(), season.Key.Year.ToString(CultureInfo.InvariantCulture), season.Last().CreatedAtUtc, season.Key.AuthorId);
        }

        var reactors = reactions.Where(r => _data.IsPresentable(r.Message.AuthorId))
            .GroupBy(r => r.Message.Id)
            .Select(g => (Message: g.First().Message, People: g.Select(r => r.ReactorId).Distinct().Count()))
            .OrderByDescending(m => m.People).ThenBy(m => m.Message.CreatedAtUtc).ThenBy(m => m.Message.Id)
            .FirstOrDefault();
        if (reactors.Message is not null)
        {
            records["reactors"] = new RecordValue(
                reactors.People, WrappedSlice.LocalStamp(reactors.Message.CreatedAtUtc), reactors.Message.CreatedAtUtc, reactors.Message.AuthorId);
        }

        return records;
    }

    // Who started in which year, and how much of this period each "class" wrote.
    public WrappedCohortsDto? Cohorts()
    {
        var cohortOf = _data.MessagesByAuthor.ToDictionary(p => p.Key, p => p.Value[0].Local.Year);
        var cohorts = cohortOf.GroupBy(p => p.Value)
            .Select(g => new WrappedCohortDto(
                g.Key,
                g.Count(),
                g.Count(p => _counts.ContainsKey(p.Key)),
                Share(g.Sum(p => (int)_counts.GetValueOrDefault(p.Key)), _slice.Messages.Count)))
            .OrderBy(c => c.Year)
            .ToList();
        if (cohorts.Count(c => c.Active > 0) < 2)
            return null;

        var debuts = _slice.Period.IsAllTime
            ? []
            : _data.MessagesByAuthor
                .Where(p => _slice.Period.Contains(p.Value[0].CreatedAtUtc) && _data.IsPresentable(p.Key))
                .OrderBy(p => p.Value[0].CreatedAtUtc)
                .Select(p => _slice.Member(p.Key))
                .ToList();

        var oldest = cohorts.First(c => c.Active > 0).Year;
        var oldGuard = cohortOf
            .Where(p => p.Value == oldest && _counts.ContainsKey(p.Key) && _data.IsPresentable(p.Key))
            .OrderByDescending(p => _counts[p.Key])
            .ThenBy(p => p.Key)
            .Take(8)
            .Select(p => _slice.Member(p.Key))
            .ToList();

        return new WrappedCohortsDto(cohorts, debuts, oldGuard);
    }

    private static double Share(double part, double whole) => whole <= 0 ? 0 : Math.Round(part / whole, 4);
}
