using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiscordEventService.Data.Entities.Events;

namespace DiscordEventService.Services.GatewayFrames;

internal static class GatewayFrameParser
{
    private const int DispatchOpCode = 0;

    // These carry a token that lets its holder act as the bot.
    private static readonly HashSet<string> EventsWithToken = new(StringComparer.Ordinal) { "VOICE_SERVER_UPDATE", "INTERACTION_CREATE" };

    // The guild object itself: its id is "id", not "guild_id".
    private static readonly HashSet<string> GuildObjectEvents = new(StringComparer.Ordinal) { "GUILD_CREATE", "GUILD_UPDATE", "GUILD_DELETE" };

    // Null = not stored: heartbeats and logins, and every event outside a guild, because a private
    // message to the bot stays out of this table.
    public static GatewayFrameEntity? Parse(ReceivedFrame frame)
    {
        using var document = JsonDocument.Parse(frame.Bytes);
        var root = document.RootElement;

        if (root.GetProperty("op").GetInt32() != DispatchOpCode
            || root.GetProperty("t").GetString() is not { } eventName
            || !root.TryGetProperty("d", out var data)
            || data.ValueKind != JsonValueKind.Object
            || GuildIdOf(eventName, data) is not { } guildId)
        {
            return null;
        }

        return new GatewayFrameEntity
        {
            EventName = eventName,
            GuildDiscordId = guildId,
            Sequence = root.TryGetProperty("s", out var sequence) && sequence.ValueKind == JsonValueKind.Number ? sequence.GetInt32() : null,
            PayloadJson = EventsWithToken.Contains(eventName) ? WithoutToken(data) : data.GetRawText(),
            ReceivedAtUtc = frame.ReceivedAtUtc,
        };
    }

    private static ulong? GuildIdOf(string eventName, JsonElement data) =>
        data.TryGetProperty(GuildObjectEvents.Contains(eventName) ? "id" : "guild_id", out var id)
        && id.ValueKind == JsonValueKind.String
        && ulong.TryParse(id.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static string WithoutToken(JsonElement data)
    {
        var copy = JsonObject.Create(data)!;
        copy.Remove("token");
        return copy.ToJsonString();
    }
}
