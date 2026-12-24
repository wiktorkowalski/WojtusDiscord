using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Services.GatewayFrames;
using DSharpPlus.Entities;

namespace DiscordEventService.Services;

// What one activity of a presence says: an element of presence_events.activities_*_json and the source
// of an activities row. Ids are strings, because a browser rounds a snowflake number.
internal sealed record ActivitySnapshot
{
    private const string SpotifyName = "Spotify";
    private const string SpotifyArtistSeparator = "; ";

    // The column limits of ActivityEntityConfiguration.
    private const int LongText = 1024;
    private const int UrlText = 512;
    private const int ShortText = 256;

    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public string? Name { get; init; }
    public required int Type { get; init; }
    public string? StreamUrl { get; init; }
    public string? Details { get; init; }
    public string? State { get; init; }
    public string? ApplicationId { get; init; }
    public DateTime? StartedAtUtc { get; init; }
    public DateTime? EndsAtUtc { get; init; }
    public string? LargeImageUrl { get; init; }
    public string? LargeImageText { get; init; }
    public string? SmallImageUrl { get; init; }
    public string? SmallImageText { get; init; }
    public string? PartyId { get; init; }
    public int? PartyCurrentSize { get; init; }
    public int? PartyMaxSize { get; init; }
    public IReadOnlyList<string>? Buttons { get; init; }
    public string? EmojiId { get; init; }
    public string? EmojiName { get; init; }
    public string? SpotifyTrackId { get; init; }

    private bool IsSpotify => Type == (int)DiscordActivityType.ListeningTo && Name == SpotifyName;

    public static List<ActivitySnapshot> FromAll(IReadOnlyList<DiscordActivity>? activities, FrameDetails details) =>
        [.. (activities ?? []).Select(a => From(a, details))];

    public static string? Serialize(List<ActivitySnapshot> activities) =>
        activities.Count == 0 ? null : JsonSerializer.Serialize(activities, JsonOptions);

    public bool IsSameActivity(ActivityEntity row) =>
        row.Name == Name && row.ActivityType == Type
        && (!IsSpotify || (row.SpotifySongTitle == Clean(Details, ShortText) && row.State == State));

    public void CopyTo(ActivityEntity row)
    {
        row.StreamUrl = StreamUrl;
        row.Details = Details;
        row.State = State;
        row.ApplicationId = ParseId(ApplicationId);
        row.StartedAtUtc = StartedAtUtc;
        row.EndsAtUtc = EndsAtUtc;
        row.LargeImageUrl = LargeImageUrl;
        row.LargeImageText = LargeImageText;
        row.SmallImageUrl = SmallImageUrl;
        row.SmallImageText = SmallImageText;
        row.PartyId = PartyId;
        row.PartyCurrentSize = PartyCurrentSize;
        row.PartyMaxSize = PartyMaxSize;
        row.ButtonsJson = Buttons is { Count: > 0 } ? JsonSerializer.Serialize(Buttons) : null;
        row.CustomStatusEmojiId = ParseId(EmojiId);
        row.CustomStatusEmojiName = EmojiName;

        if (!IsSpotify)
            return;

        // Spotify puts the song in details, the artists in state and the album in the image text.
        row.SpotifySongTitle = Clean(Details, ShortText);
        // The row is the same song, so an id that is known stays.
        row.SpotifyTrackId = SpotifyTrackId ?? row.SpotifyTrackId;
        row.SpotifyArtistsJson = State is null ? null : JsonSerializer.Serialize(State.Split(SpotifyArtistSeparator));
        row.SpotifyAlbumTitle = LargeImageText;
        row.SpotifyAlbumArtUrl = LargeImageUrl;
        row.SpotifyTrackStartUtc = StartedAtUtc;
        row.SpotifyTrackEndUtc = EndsAtUtc;
    }

    private static ActivitySnapshot From(DiscordActivity activity, FrameDetails details)
    {
        var rich = activity.RichPresence;
        var custom = activity.CustomStatus;
        return new ActivitySnapshot
        {
            Name = Clean(activity.Name, ShortText),
            Type = (int)activity.ActivityType,
            StreamUrl = Clean(activity.StreamUrl, UrlText),
            Details = Clean(rich?.Details, LongText),
            State = Clean(custom?.Name ?? rich?.State, LongText),
            ApplicationId = FormatId(rich?.Application?.Id),
            StartedAtUtc = rich?.StartTimestamp?.UtcDateTime,
            EndsAtUtc = rich?.EndTimestamp?.UtcDateTime,
            LargeImageUrl = Clean(ImageUrl(rich?.LargeImage), UrlText),
            LargeImageText = Clean(rich?.LargeImageText, ShortText),
            SmallImageUrl = Clean(ImageUrl(rich?.SmallImage), UrlText),
            SmallImageText = Clean(rich?.SmallImageText, ShortText),
            PartyId = FormatId(rich?.PartyId),
            PartyCurrentSize = (int?)rich?.CurrentPartySize,
            PartyMaxSize = (int?)rich?.MaximumPartySize,
            Buttons = rich?.Buttons?.Select(b => Clean(b, ShortText) ?? string.Empty).ToList(),
            EmojiId = custom?.Emoji is { Id: not 0 } emoji ? FormatId(emoji.Id) : null,
            EmojiName = Clean(custom?.Emoji?.Name, ShortText),
            SpotifyTrackId = rich is { StartTimestamp: { } start, Details: { } song }
                ? Clean(details.SpotifyTrackId(start.UtcDateTime, song), ShortText)
                : null
        };
    }

    // DSharpPlus builds the URL of an application asset from the application, and throws without one.
    private static string? ImageUrl(DiscordAsset? asset) =>
        asset is null or DiscordApplicationAsset { Application: null } ? null : asset.Url.ToString();

    // The text comes from any game or app. Postgres rejects a NUL character, and one bad field must
    // not lose the whole presence event.
    private static string? Clean(string? text, int maxLength)
    {
        var clean = text?.Replace("\0", "", StringComparison.Ordinal);
        if (clean is null || clean.Length <= maxLength)
            return clean;

        var end = char.IsHighSurrogate(clean[maxLength - 1]) ? maxLength - 1 : maxLength;
        return clean[..end];
    }

    private static string? FormatId(ulong? id) => id?.ToString(CultureInfo.InvariantCulture);

    private static ulong? ParseId(string? id) => id is null ? null : ulong.Parse(id, CultureInfo.InvariantCulture);
}
