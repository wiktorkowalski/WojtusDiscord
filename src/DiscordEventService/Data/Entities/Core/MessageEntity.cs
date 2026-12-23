namespace DiscordEventService.Data.Entities.Core;

public class MessageEntity : ITimestamped
{
    public Guid Id { get; set; }
    public ulong DiscordId { get; set; }
    public Guid ChannelId { get; set; }
    public Guid GuildId { get; set; }
    public Guid AuthorId { get; set; }

    public string? Content { get; set; }
    public ulong? ReplyToDiscordId { get; set; }

    public bool HasAttachments { get; set; }
    public bool HasEmbeds { get; set; }
    public string? AttachmentsJson { get; set; }
    public string? EmbedsJson { get; set; }
    public int Flags { get; set; }

    // Discord's message type (0 text, 7 join, 19 reply, 46 poll result, ...). null on a row stored before
    // 2026-12-23 that got no update since: there the type is unknown, and the three columns below too.
    public int? Type { get; set; }
    public string? StickersJson { get; set; }
    public string? PollJson { get; set; }
    public string? ForwardJson { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime? EditedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }

    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastUpdatedUtc { get; set; }

    // Navigation properties - Core (FKs now NOT NULL per §P2.6)
    public GuildEntity Guild { get; set; } = null!;
    public ChannelEntity Channel { get; set; } = null!;
    public UserEntity Author { get; set; } = null!;

    // EditHistory uses Guid MessageId FK; kept after §P2.3
    public ICollection<MessageEditHistoryEntity> EditHistory { get; set; } = [];
}
