namespace DiscordEventService.Data.Entities.Events;

// Persisted as int in the DB — values are a data contract; never renumber or strip explicit values.
public enum ChannelEventType
{
    Created = 0,
    Updated = 1,
    Deleted = 2,
    PinsUpdated = 3,
    VoiceStatusUpdated = 4,
    VoiceStartTimeUpdated = 5
}

public class ChannelEventEntity
{
    public Guid Id { get; set; }
    public ulong ChannelDiscordId { get; set; }
    public ulong GuildDiscordId { get; set; }
    public int ChannelType { get; set; }
    public ChannelEventType EventType { get; set; }
    public string? NameBefore { get; set; }
    public string? NameAfter { get; set; }
    public string? TopicBefore { get; set; }
    public string? TopicAfter { get; set; }
    public int? PositionBefore { get; set; }
    public int? PositionAfter { get; set; }

    // Only on Updated: the changed settings without a column of their own (ChangeSet).
    public string? ChangesJson { get; set; }

    // Only on VoiceStatusUpdated; null there = the status was removed.
    public string? VoiceStatus { get; set; }

    // Only on VoiceStartTimeUpdated; null there = the last member left the voice channel.
    public DateTime? VoiceStartedAtUtc { get; set; }

    public DateTime EventTimestampUtc { get; set; }
    public DateTime ReceivedAtUtc { get; set; }

    public string? RawEventJson { get; set; }
}
