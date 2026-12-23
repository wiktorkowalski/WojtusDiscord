using System.Globalization;
using System.Text.Json;
using DiscordEventService.Data.Entities.Events;

namespace DiscordEventService.Services.GatewayFrames;

internal static class AuditLogFrameParser
{
    private const string EventName = "GUILD_AUDIT_LOG_ENTRY_CREATE";
    private const long DiscordEpochMilliseconds = 1420070400000;
    private const int SnowflakeTimestampShift = 22;

    public static AuditLogEventEntity? Parse(GatewayFrameEntity frame)
    {
        if (frame.EventName != EventName)
            return null;

        using var document = JsonDocument.Parse(frame.PayloadJson);
        var entry = document.RootElement;
        var id = Snowflake(entry, "id") ?? throw new JsonException("The audit log entry has no id");

        return new AuditLogEventEntity
        {
            AuditLogDiscordId = id,
            GuildDiscordId = frame.GuildDiscordId,
            UserDiscordId = Snowflake(entry, "user_id"),
            TargetDiscordId = Snowflake(entry, "target_id"),
            ActionType = entry.GetProperty("action_type").GetInt32(),
            Reason = entry.TryGetProperty("reason", out var reason) ? reason.GetString() : null,
            ChangesJson = Text(entry, "changes"),
            OptionsJson = Text(entry, "options"),
            // The id holds the time of the action on Discord's side.
            EventTimestampUtc = DateTimeOffset
                .FromUnixTimeMilliseconds((long)(id >> SnowflakeTimestampShift) + DiscordEpochMilliseconds).UtcDateTime,
            ReceivedAtUtc = frame.ReceivedAtUtc,
        };
    }

    private static ulong? Snowflake(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && ulong.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    private static string? Text(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.Array or JsonValueKind.Object
            ? value.GetRawText()
            : null;
}
