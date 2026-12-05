using System.Globalization;

namespace DiscordEventService.Services.Wrapped;

// The little Polish the award texts need. Done by hand: the container may run with invariant
// globalization, where a pl-PL culture formats nothing.
internal static class WrappedPolish
{
    private const char Nbsp = ' ';

    // 1 wiadomość, 2-4 wiadomości, 5+ wiadomości (and 12-14 too, and 22-24 again not).
    public static string Plural(long count, string one, string few, string many)
    {
        var n = Math.Abs(count);
        if (n == 1)
            return one;

        return n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? few : many;
    }

    // "12 345": groups of three with a no-break space, as Polish writes thousands.
    public static string Number(long value)
    {
        var digits = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
        var grouped = new System.Text.StringBuilder();
        for (var i = 0; i < digits.Length; i++)
        {
            if (i > 0 && (digits.Length - i) % 3 == 0 && digits.Length > 4)
                grouped.Append(Nbsp);
            grouped.Append(digits[i]);
        }

        return (value < 0 ? "-" : string.Empty) + grouped;
    }

    // "3,5": one decimal with a comma, and no ",0".
    public static string Decimal(double value)
    {
        var rounded = Math.Round(value, 1);
        var whole = (long)Math.Truncate(rounded);
        var tenth = (int)Math.Round(Math.Abs(rounded - whole) * 10);
        return tenth == 0 ? Number(whole) : $"{(rounded < 0 && whole == 0 ? "-" : string.Empty)}{Number(whole)},{tenth}";
    }

    public static string Percent(double share) => Number((long)Math.Round(share * 100)) + "%";

    public static string Count(long count, string one, string few, string many) =>
        Number(count) + Nbsp + Plural(count, one, few, many);

    public static string Hours(double hours) => Decimal(hours) + Nbsp + "godz.";
}
