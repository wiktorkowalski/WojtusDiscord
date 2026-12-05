using System.Globalization;

namespace DiscordEventService.Configuration;

// Wojtuś Wrapped: who may open it. An admin always can; the members of the guild from the premiere on.
// Set on orion as Wrapped__PremiereUtc / Wrapped__AdminPreview in .env; a change needs a restart.
internal sealed class WrappedOptions
{
    public const string SectionName = "Wrapped";

    public const string PremiereHint = "an ISO moment such as 2026-12-20T19:00:00+01:00 (without an offset it is UTC)";

    // Read by hand and never by the binder, which would take a moment without an offset for the
    // container's local time and a date like 05/06 for whatever its culture makes of it.
    private static readonly string[] Formats =
    [
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
        "yyyy-MM-dd",
    ];

    // The premiere. From this moment every member of the guild may open the server's story and
    // their own one. Unset or empty (the default) keeps Wrapped a preview for admins, and so
    // does a moment that has not come yet.
    public string? PremiereUtc { get; set; }

    // Whether an admin may open the personal story of somebody else: how the stories get checked.
    // Null (the default) = until the premiere only. From that moment a personal story is its
    // owner's alone, admins included, unless this says true. A member never can, whatever it says.
    public bool? AdminPreview { get; set; }

    // Null = no premiere. A value that is no moment is no premiere either, and stops the start.
    public DateTimeOffset? Premiere => TryReadPremiere(out var premiere) ? premiere : null;

    public bool TryReadPremiere(out DateTimeOffset? premiere)
    {
        premiere = null;
        if (string.IsNullOrWhiteSpace(PremiereUtc))
            return true;

        if (!DateTimeOffset.TryParseExact(
                PremiereUtc.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment))
            return false;

        premiere = moment;
        return true;
    }
}
