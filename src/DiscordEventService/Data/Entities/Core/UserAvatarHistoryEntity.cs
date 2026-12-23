namespace DiscordEventService.Data.Entities.Core;

public class UserAvatarHistoryEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    // null = the default avatar.
    public string? AvatarHashBefore { get; set; }
    public string? AvatarHashAfter { get; set; }
    public DateTime ChangedAtUtc { get; set; }

    public UserEntity User { get; set; } = null!;
}
