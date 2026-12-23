namespace DiscordEventService.Data.Entities.Events;

public class GatewayFrameEntity
{
    public Guid Id { get; set; }

    // Discord's own name, for example MESSAGE_CREATE.
    public string EventName { get; set; } = string.Empty;

    public ulong GuildDiscordId { get; set; }

    // Discord's sequence number: it orders the frames of one session and starts again in the next.
    public int? Sequence { get; set; }

    // The "d" of the frame as Discord sent it.
    public string PayloadJson { get; set; } = string.Empty;

    public DateTime ReceivedAtUtc { get; set; }
}
