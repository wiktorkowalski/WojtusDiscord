using System.Text.Json;

namespace DiscordEventService.Services.Wrapped;

// One presence event: the state after it. ActivitiesJson is presence_events.activities_after_json,
// an array of { name, type, streamUrl }, or null when the user runs nothing.
internal readonly record struct PresenceRow(
    ulong UserId, DateTime AtUtc, int DesktopStatus, int MobileStatus, int WebStatus, string? ActivitiesJson);

internal sealed record PresenceFacts(List<ActivitySession> Activities, List<WrappedDeviceTime> DeviceTime);

// Games, the Spotify marker and time per device, from presence_events. Not from the activities
// table: a missed "stop" leaves a row there that later sessions keep touching (see
// StatsController.WindowTopActivitiesAsync). A presence event carries the whole state, so the
// time to the user's next event is one segment in that state.
// A segment that runs into bot downtime ends where the downtime starts: at boot the bot
// snapshots the presence of everyone who is online (BootQuickSyncService), which opens the next
// segment, and for somebody who went offline meanwhile there is nothing to count.
internal static class PresenceTimeline
{
    // DiscordActivityType values the sessions keep. Custom status (4) carries no text here.
    public const int Playing = 0;
    public const int Streaming = 1;
    public const int Listening = 2;

    // The game was closed and opened again, or the bot restarted: still one sitting.
    private static readonly TimeSpan SameSessionBreak = TimeSpan.FromMinutes(5);

    // A segment longer than this says nothing about the device: the client that reported
    // "online" is long gone. Only the device shares use it; games have no such cap, because
    // a game left running for a day is a real (if idle) session.
    private static readonly TimeSpan MaxDeviceSegment = TimeSpan.FromHours(12);

    // DiscordUserStatus as presence_events stores it.
    private const int StatusOffline = 0;
    private const int StatusOnline = 1;
    private const int StatusDoNotDisturb = 4;

    // rows: every presence event of the guild, ordered by user and then by time.
    public static PresenceFacts Build(IEnumerable<PresenceRow> rows, DowntimeWindows downtime)
    {
        List<ActivitySession> sessions = [];
        Dictionary<(ulong UserId, int Year), double[]> devices = [];
        Dictionary<(string Name, int Type), OpenSession> open = [];

        PresenceRow? previous = null;
        foreach (var row in rows)
        {
            if (previous is { } prev)
            {
                if (prev.UserId == row.UserId)
                    AddSegment(prev, row.AtUtc, downtime, open, sessions, devices);
                else
                    Close(open, sessions, prev.UserId, before: null);
            }

            previous = row;
        }

        if (previous is { } last)
            Close(open, sessions, last.UserId, before: null);

        var deviceTime = devices
            .Select(d => new WrappedDeviceTime(d.Key.UserId, d.Key.Year, d.Value[0], d.Value[1], d.Value[2], d.Value[3]))
            .ToList();
        return new PresenceFacts(sessions, deviceTime);
    }

    private static void AddSegment(
        PresenceRow row, DateTime nextAtUtc, DowntimeWindows downtime,
        Dictionary<(string Name, int Type), OpenSession> open, List<ActivitySession> sessions,
        Dictionary<(ulong UserId, int Year), double[]> devices)
    {
        if (nextAtUtc <= row.AtUtc)
            return;

        // The part before the first downtime; the whole segment when no downtime touches it.
        var end = downtime.CutAtFirst(row.AtUtc, nextAtUtc);
        var seconds = (end - row.AtUtc).TotalSeconds;
        if (seconds <= 0)
            return;

        if (end - row.AtUtc <= MaxDeviceSegment
            && (row.DesktopStatus != StatusOffline || row.MobileStatus != StatusOffline || row.WebStatus != StatusOffline))
        {
            var key = (row.UserId, WrappedPeriod.ToLocal(row.AtUtc).Year);
            if (!devices.TryGetValue(key, out var totals))
                devices[key] = totals = new double[4];
            if (row.DesktopStatus != StatusOffline) totals[0] += seconds;
            if (row.MobileStatus != StatusOffline) totals[1] += seconds;
            if (row.WebStatus != StatusOffline) totals[2] += seconds;
            totals[3] += seconds;
        }

        Close(open, sessions, row.UserId, before: row.AtUtc - SameSessionBreak);
        if (row.ActivitiesJson is null)
            return;

        var atKeyboard = AtKeyboard(row);
        foreach (var activity in ParseActivities(row.ActivitiesJson))
        {
            if (!open.TryGetValue(activity, out var session))
                open[activity] = session = new OpenSession(row.AtUtc);

            session.EndUtc = end;
            session.Seconds += seconds;
            if (atKeyboard)
                session.ActiveSeconds += seconds;
            session.Updates++;
        }
    }

    // Somebody is at the game, not only the game at the screen: the client that runs it says
    // online or do-not-disturb. The desktop client reports games; when it is not there (a
    // console, a phone), the other clients decide.
    private static bool AtKeyboard(PresenceRow row) =>
        IsActive(row.DesktopStatus)
        || (row.DesktopStatus == StatusOffline && (IsActive(row.MobileStatus) || IsActive(row.WebStatus)));

    private static bool IsActive(int status) => status is StatusOnline or StatusDoNotDisturb;

    // Closes the user's open sessions that ended before the given instant; all of them for null.
    private static void Close(
        Dictionary<(string Name, int Type), OpenSession> open, List<ActivitySession> sessions, ulong userId, DateTime? before)
    {
        if (open.Count == 0)
            return;

        foreach (var (key, session) in open.Where(o => before is null || o.Value.EndUtc < before).ToList())
        {
            sessions.Add(new ActivitySession(
                userId, key.Name, key.Type, session.StartUtc, session.EndUtc, session.Seconds, session.ActiveSeconds, session.Updates));
            open.Remove(key);
        }
    }

    // Distinct (name, type) of the kept types. A payload that is not the expected array gives nothing.
    internal static HashSet<(string Name, int Type)> ParseActivities(string json)
    {
        HashSet<(string, int)> activities = [];
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return activities;

            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object
                    || !element.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String
                    || !element.TryGetProperty("type", out var type) || !type.TryGetInt32(out var typeValue))
                    continue;

                if (typeValue is Playing or Streaming or Listening && name.GetString() is { Length: > 0 } value)
                    activities.Add((value, typeValue));
            }
        }
        catch (JsonException)
        {
            // One unreadable row must not cost the whole Wrapped.
        }

        return activities;
    }

    private sealed class OpenSession(DateTime startUtc)
    {
        public DateTime StartUtc { get; } = startUtc;
        public DateTime EndUtc { get; set; } = startUtc;
        public double Seconds { get; set; }
        public double ActiveSeconds { get; set; }
        public int Updates { get; set; }
    }
}
