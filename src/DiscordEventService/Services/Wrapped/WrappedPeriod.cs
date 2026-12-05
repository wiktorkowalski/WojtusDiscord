using System.Globalization;

namespace DiscordEventService.Services.Wrapped;

// One Wrapped window: a calendar year in guild-local time, or the whole history ("all").
// ToUtc is exclusive. A year that has not ended stops at "now": IsComplete says which.
internal sealed record WrappedPeriod(string Key, int? Year, DateTime FromUtc, DateTime ToUtc, bool IsComplete)
{
    public const string AllKey = "all";

    // The same zone the stats endpoints bucket by (StatsController.Tz).
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");

    public bool IsAllTime => Year is null;

    public bool Contains(DateTime utc) => utc >= FromUtc && utc < ToUtc;

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    public static WrappedPeriod ForYear(int year, DateTime nowUtc)
    {
        var from = LocalMidnightUtc(year);
        var end = LocalMidnightUtc(year + 1);
        return new WrappedPeriod(
            year.ToString(CultureInfo.InvariantCulture), year, from, end < nowUtc ? end : nowUtc, IsComplete: nowUtc >= end);
    }

    public static WrappedPeriod AllTime(DateTime nowUtc) =>
        new(AllKey, null, DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc), nowUtc, IsComplete: false);

    // "all" or a year between the first year with data and the current local year. Null = not a period.
    public static WrappedPeriod? Parse(string? key, int firstYear, DateTime nowUtc)
    {
        if (string.Equals(key, AllKey, StringComparison.OrdinalIgnoreCase))
            return AllTime(nowUtc);

        return int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            && year >= firstYear && year <= ToLocal(nowUtc).Year
                ? ForYear(year, nowUtc)
                : null;
    }

    // The year before, for year-over-year numbers. Null for "all".
    public WrappedPeriod? Previous(DateTime nowUtc) => Year is { } year ? ForYear(year - 1, nowUtc) : null;

    private static DateTime LocalMidnightUtc(int year) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), Zone);
}
