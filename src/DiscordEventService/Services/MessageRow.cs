using DiscordEventService.Data.Entities.Core;
using DSharpPlus.Entities;

namespace DiscordEventService.Services;

// The messages row of a Discord message, one map for the live handler, the backfill job and the boot quick-sync.
internal static class MessageRow
{
    public static MessageEntity Build(DiscordMessage message, Guid guildId, Guid channelId, Guid authorId)
    {
        var details = MessageDetails.Of(message);
        return new MessageEntity
        {
            DiscordId = message.Id,
            ChannelId = channelId,
            GuildId = guildId,
            AuthorId = authorId,
            Content = string.IsNullOrEmpty(message.Content) ? null : message.Content,
            ReplyToDiscordId = ReplyTo(message),
            HasAttachments = message.Attachments.Count > 0,
            HasEmbeds = message.Embeds.Count > 0,
            AttachmentsJson = MessageJson.Attachments(message.Attachments),
            EmbedsJson = MessageJson.Embeds(message.Embeds),
            Flags = (int)(message.Flags ?? 0),
            Type = details.Type,
            StickersJson = details.StickersJson,
            PollJson = details.PollJson,
            ForwardJson = details.ForwardJson,
            CreatedAtUtc = message.Timestamp.UtcDateTime,
            EditedAtUtc = message.EditedTimestamp?.UtcDateTime,
        };
    }

    // Discord sends no referenced_message for a reply to a deleted message, only its id.
    public static ulong? ReplyTo(DiscordMessage message) =>
        message.ReferencedMessage?.Id
        ?? (message.MessageType is DiscordMessageType.Reply ? message.Reference?.Message?.Id : null);
}
