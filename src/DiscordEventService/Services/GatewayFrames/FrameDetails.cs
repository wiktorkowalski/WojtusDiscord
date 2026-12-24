using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace DiscordEventService.Services.GatewayFrames;

// Two values that Discord sends and no DSharpPlus object holds: the Spotify track id and the super reaction
// flag. They are read from the frame before DSharpPlus gets it, so a handler always finds them here.
internal sealed class FrameDetails(IMemoryCache cache, ILogger<FrameDetails> logger)
{
    // Every presence of a user repeats the current song, so an entry only has to outlive one song.
    private static readonly TimeSpan TrackLifetime = TimeSpan.FromHours(6);
    private static readonly TimeSpan BurstLifetime = TimeSpan.FromMinutes(10);

    // Runs in the gateway read loop: no exception may leave it, and most frames stop at the search.
    public void Record(ReadOnlyMemory<byte> frame)
    {
        try
        {
            if (frame.Span.IndexOf("\"sync_id\""u8) >= 0 || frame.Span.IndexOf("\"burst\""u8) >= 0)
                RecordDetails(frame);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cannot read the details of a gateway frame of {SizeBytes} bytes; a track id or a super reaction is not stored", frame.Length);
        }
    }

    public string? SpotifyTrackId(DateTime startedAtUtc, string song) => cache.Get<string>(new TrackKey(startedAtUtc, song));

    // Once per frame: the same reaction can come back later as a normal one.
    public bool TakeBurst(bool isAdded, ulong messageId, ulong userId, ulong emojiId, string emojiName)
    {
        var key = BurstKey.Of(isAdded, messageId, userId, emojiId, emojiName);
        if (!cache.TryGetValue(key, out _))
            return false;

        cache.Remove(key);
        return true;
    }

    private void RecordDetails(ReadOnlyMemory<byte> frame)
    {
        using var document = JsonDocument.Parse(frame);
        var root = document.RootElement;
        if (!root.TryGetProperty("t", out var name) || !root.TryGetProperty("d", out var data))
            return;

        switch (name.GetString())
        {
            case "PRESENCE_UPDATE":
                RecordTracks(data);
                break;
            case "GUILD_CREATE" when data.TryGetProperty("presences", out var presences):
                foreach (var presence in presences.EnumerateArray())
                    RecordTracks(presence);
                break;
            case "MESSAGE_REACTION_ADD":
                RecordBurst(isAdded: true, data);
                break;
            case "MESSAGE_REACTION_REMOVE":
                RecordBurst(isAdded: false, data);
                break;
        }
    }

    private void RecordTracks(JsonElement presence)
    {
        if (!presence.TryGetProperty("activities", out var activities) || activities.ValueKind != JsonValueKind.Array)
            return;

        foreach (var activity in activities.EnumerateArray())
        {
            if (activity.TryGetProperty("sync_id", out var trackId) && trackId.ValueKind == JsonValueKind.String
                && activity.TryGetProperty("details", out var song) && song.ValueKind == JsonValueKind.String
                && activity.TryGetProperty("timestamps", out var timestamps)
                && timestamps.TryGetProperty("start", out var start) && start.TryGetInt64(out var startMilliseconds))
            {
                var startedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(startMilliseconds).UtcDateTime;
                cache.Set(new TrackKey(startedAtUtc, song.GetString()!), trackId.GetString(), TrackLifetime);
            }
        }
    }

    private void RecordBurst(bool isAdded, JsonElement reaction)
    {
        if (!reaction.TryGetProperty("burst", out var burst) || burst.ValueKind != JsonValueKind.True)
            return;

        var emoji = reaction.GetProperty("emoji");
        var emojiId = emoji.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? Snowflake(id) : 0;
        var emojiName = emoji.TryGetProperty("name", out var emojiText) ? emojiText.GetString() : null;
        cache.Set(
            BurstKey.Of(isAdded, Snowflake(reaction.GetProperty("message_id")), Snowflake(reaction.GetProperty("user_id")), emojiId, emojiName ?? string.Empty),
            true, BurstLifetime);
    }

    private static ulong Snowflake(JsonElement value) => ulong.Parse(value.GetString()!, CultureInfo.InvariantCulture);

    private sealed record TrackKey(DateTime StartedAtUtc, string Song);

    private sealed record BurstKey(bool IsAdded, ulong MessageId, ulong UserId, ulong EmojiId, string EmojiName)
    {
        // A custom emoji can lose or change its name; the id is enough.
        public static BurstKey Of(bool isAdded, ulong messageId, ulong userId, ulong emojiId, string emojiName) =>
            new(isAdded, messageId, userId, emojiId, emojiId == 0 ? emojiName : string.Empty);
    }
}
