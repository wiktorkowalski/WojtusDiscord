namespace DiscordEventService.Data.Entities.Events;

// Persisted as int in the DB — values are a data contract; never renumber or strip explicit values.
public enum GuildEventType
{
    Updated = 0,
    Available = 1,
    Unavailable = 2,
    // The bot is no longer in the guild.
    Left = 3
}

public class GuildEventEntity
{
    public Guid Id { get; set; }
    public ulong GuildDiscordId { get; set; }
    public GuildEventType EventType { get; set; }

    public string? NameBefore { get; set; }
    public string? NameAfter { get; set; }
    public string? IconHashBefore { get; set; }
    public string? IconHashAfter { get; set; }
    public ulong? OwnerDiscordIdBefore { get; set; }
    public ulong? OwnerDiscordIdAfter { get; set; }
    // Only on Updated: the changed settings without a column of their own (ChangeSet).
    public string? ChangesJson { get; set; }

    public DateTime EventTimestampUtc { get; set; }
    public DateTime ReceivedAtUtc { get; set; }

    public string? RawEventJson { get; set; }
}
