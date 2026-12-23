using System.Data;
using DiscordEventService.Configuration;
using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Conversations;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace DiscordEventService.Services.Wrapped;

// Reads the facts of WrappedDataset. Lean projections, no tracking; the one big table
// (presence_events) is streamed row by row and folded on the way.
internal sealed partial class WrappedDatasetLoader(DiscordDbContext db, IOptions<ConversationOptions> conversationOptions)
{
    private const long DiscordEpochMs = 1420070400000;
    private const string WebhookDiscriminator = "0000";

    // A deleted account was a bot when it answered this many commands this fast, and that was this
    // much of all it wrote. A person in a channel full of commands gets there by accident now and then.
    private const int MinCommandAnswers = 10;
    private const double MinCommandAnswerShare = 0.1;
    private static readonly TimeSpan CommandAnswerWindow = TimeSpan.FromSeconds(5);

    [GeneratedRegex(@"<@!?(\d+)>")]
    private static partial Regex UserMention();

    public static DateTime SnowflakeTime(ulong snowflake) =>
        DateTimeOffset.FromUnixTimeMilliseconds((long)(snowflake >> 22) + DiscordEpochMs).UtcDateTime;

    // Null = the bot knows no guild yet.
    public async Task<WrappedDataset?> LoadAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        // Single-guild deployment: the same pick as GuildController, so both show one server.
        var guild = await db.Guilds.AsNoTracking()
            .OrderBy(g => g.LeftAtUtc == null ? 0 : 1)
            .ThenBy(g => g.FirstSeenUtc)
            .Select(g => new { g.Id, g.DiscordId, g.Name, g.IconHash })
            .FirstOrDefaultAsync(cancellationToken);
        if (guild is null)
            return null;

        var guildId = guild.DiscordId;
        var users = await LoadUsersAsync(guild.Id, cancellationToken);
        var usersBySnowflake = users.Values.ToDictionary(u => u.Id);
        var (channels, channelsByRowId, hidden) = await LoadChannelsAsync(guild.Id, cancellationToken);

        bool IsHuman(ulong id) => usersBySnowflake.TryGetValue(id, out var user) && !user.IsBot;
        ulong? Home(ulong channelId) => hidden.Contains(channelId)
            ? null
            : channels.TryGetValue(channelId, out var channel) ? channel.HomeId : channelId;

        var messageRows = await db.Messages.AsNoTracking()
            .Where(m => m.GuildId == guild.Id)
            .OrderBy(m => m.CreatedAtUtc)
            .ThenBy(m => m.DiscordId)
            .Select(m => new
            {
                m.DiscordId,
                m.AuthorId,
                m.ChannelId,
                m.CreatedAtUtc,
                m.Content,
                m.ReplyToDiscordId,
                m.HasAttachments,
                m.HasEmbeds,
                m.IsDeleted,
                IsEdited = m.EditedAtUtc != null,
            })
            .ToListAsync(cancellationToken);

        // A bot whose account was deleted is "Deleted User" like anybody who left, and no flag says
        // what it was. What it did says it: it kept answering commands within seconds.
        Dictionary<Guid, (int Answers, int Messages)> deleted = [];
        Dictionary<Guid, (Guid AuthorId, DateTime AtUtc, bool IsCommand)> lastIn = [];
        foreach (var row in messageRows)
        {
            var isCommand = WrappedText.IsCommand(row.Content ?? string.Empty);
            if (!isCommand && users.TryGetValue(row.AuthorId, out var writer) && writer is { IsDeleted: true, IsBot: false })
            {
                var answers = lastIn.TryGetValue(row.ChannelId, out var last) && last.IsCommand && last.AuthorId != row.AuthorId
                    && row.CreatedAtUtc - last.AtUtc <= CommandAnswerWindow;
                var seen = deleted.GetValueOrDefault(row.AuthorId);
                deleted[row.AuthorId] = (seen.Answers + (answers ? 1 : 0), seen.Messages + 1);
            }

            lastIn[row.ChannelId] = (row.AuthorId, row.CreatedAtUtc, isCommand);
        }

        foreach (var (id, seen) in deleted)
        {
            if (seen.Answers >= MinCommandAnswers && seen.Answers >= MinCommandAnswerShare * seen.Messages)
                usersBySnowflake[users[id].Id] = users[id] = users[id] with { IsBot = true };
        }

        List<WrappedMessage> messages = new(messageRows.Count);
        Dictionary<ulong, ulong> messageAuthors = new(messageRows.Count);
        Dictionary<ulong, WrappedMessage> messagesById = new(messageRows.Count);
        foreach (var row in messageRows)
        {
            if (users.TryGetValue(row.AuthorId, out var known))
                messageAuthors[row.DiscordId] = known.Id;
        }

        // In a thread the assistant opened it answers every message, pinged or not (ConversationFlow).
        var botThreads = (await db.Conversations.AsNoTracking()
                .Where(c => c.GuildDiscordId == guildId)
                .Select(c => c.ChannelDiscordId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        bool IsBot(ulong id) => usersBySnowflake.TryGetValue(id, out var user) && user.IsBot;
        foreach (var row in messageRows)
        {
            if (!users.TryGetValue(row.AuthorId, out var author))
                continue;

            if (author.IsBot || !channelsByRowId.TryGetValue(row.ChannelId, out var sourceChannel) || Home(sourceChannel) is not { } home)
                continue;

            var content = row.Content ?? string.Empty;
            var toBot = botThreads.Contains(sourceChannel)
                || WrappedText.IsCommand(content)
                || (row.ReplyToDiscordId is { } repliedTo && messageAuthors.TryGetValue(repliedTo, out var repliedAuthor) && IsBot(repliedAuthor))
                || UserMention().Matches(content).Any(m =>
                    ulong.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var mentioned) && IsBot(mentioned));

            var message = new WrappedMessage
            {
                Id = row.DiscordId,
                AuthorId = author.Id,
                ChannelId = home,
                SourceChannelId = sourceChannel,
                CreatedAtUtc = row.CreatedAtUtc,
                Local = WrappedPeriod.ToLocal(row.CreatedAtUtc),
                Content = content,
                ReplyToId = row.ReplyToDiscordId,
                HasAttachments = row.HasAttachments,
                HasEmbeds = row.HasEmbeds,
                IsDeleted = row.IsDeleted,
                IsEdited = row.IsEdited,
                ToBot = toBot,
                Text = row.IsDeleted ? MessageText.Empty : WrappedText.Analyze(content),
            };
            messages.Add(message);
            messagesById[message.Id] = message;
        }

        var reactionRows = await db.ReactionEvents.AsNoTracking()
            .Where(r => r.GuildDiscordId == guildId)
            .OrderBy(r => r.ReceivedAtUtc)
            .ThenBy(r => r.Id)
            .Select(r => new ReactionRow(
                r.MessageDiscordId, r.UserDiscordId, r.EmoteDiscordId, r.EmoteName, r.IsAnimated, r.EventType, r.ReceivedAtUtc))
            .ToListAsync(cancellationToken);
        var reactions = WrappedReactionFolder.Fold(reactionRows)
            .Where(r => IsHuman(r.UserId) && messagesById.ContainsKey(r.MessageId))
            .Select(r => new WrappedReaction(messagesById[r.MessageId], r.UserId, r.Emote, r.AddedAtUtc))
            .ToList();

        var downtime = new DowntimeWindows((await db.BotDowntimeIntervals.AsNoTracking()
                .Select(d => new { d.StartedAtUtc, d.EndedAtUtc })
                .ToListAsync(cancellationToken))
            .Select(d => new TimeRange(d.StartedAtUtc, d.EndedAtUtc ?? nowUtc)));

        var voiceRows = await db.VoiceStateEvents.AsNoTracking()
            .Where(v => v.GuildDiscordId == guildId)
            .Select(v => new VoiceEvent(
                v.UserDiscordId, v.ReceivedAtUtc, v.ChannelDiscordIdBefore, v.ChannelDiscordIdAfter,
                v.IsSelfMuted || v.IsServerMuted, v.IsSelfDeafened || v.IsServerDeafened, v.IsStreaming, v.IsVideo))
            .ToListAsync(cancellationToken);
        // A hidden channel is "not in voice" on both sides of an event, so the segments stay consistent.
        var voice = VoiceTimeline.Build(
            voiceRows.Where(v => IsHuman(v.UserId)).Select(v => v with
            {
                ChannelBefore = v.ChannelBefore is { } before && !hidden.Contains(before) ? before : null,
                ChannelAfter = v.ChannelAfter is { } after && !hidden.Contains(after) ? after : null,
            }),
            downtime);

        var typing = (await db.TypingEvents.AsNoTracking()
                .Where(t => t.GuildDiscordId == guildId)
                .Select(t => new WrappedTyping(t.UserDiscordId, t.ChannelDiscordId, t.StartedAtUtc))
                .ToListAsync(cancellationToken))
            // The channel stays the thread itself: typing is matched to the channel a message was sent in.
            .Where(t => IsHuman(t.UserId) && Home(t.ChannelId) is not null)
            .ToList();

        // A row with unchanged content is an embed or attachment update, not somebody's edit.
        var edits = (await db.MessageEditHistory.AsNoTracking()
                .Where(e => e.ContentBefore != e.ContentAfter)
                .Select(e => new { e.MessageDiscordId, e.EditedAtUtc })
                .ToListAsync(cancellationToken))
            .Where(e => messagesById.ContainsKey(e.MessageDiscordId))
            .Select(e => new WrappedEdit(messagesById[e.MessageDiscordId], e.EditedAtUtc))
            .ToList();

        var mentions = (await db.MessageMentions.AsNoTracking()
                .Where(m => m.MentionType == MessageMentionType.User && m.MentionedUserDiscordId != null && m.Message.GuildId == guild.Id)
                .Select(m => new { MessageId = m.Message.DiscordId, UserId = m.MentionedUserDiscordId!.Value })
                .ToListAsync(cancellationToken))
            .Where(m => IsHuman(m.UserId) && messagesById.ContainsKey(m.MessageId))
            .Select(m => new WrappedMention(messagesById[m.MessageId], m.UserId))
            .ToList();

        // The annotation the search shows for a meme: the newest one (MemeStatsReader).
        var memes = (await db.MemeIndex.AsNoTracking()
                .Where(m => m.GuildDiscordId == guildId && m.Status == MemeIndexStatus.Indexed)
                .Select(m => new
                {
                    m.MessageDiscordId,
                    m.AttachmentDiscordId,
                    m.ContentHash,
                    Annotation = m.Annotations
                        .OrderByDescending(a => a.IndexedAtUtc)
                        .ThenBy(a => a.ModelId)
                        .ThenBy(a => a.PromptVersion)
                        .Select(a => new { a.Templates, a.Tags, a.Franchise, a.Source, a.ImageKind })
                        .FirstOrDefault(),
                })
                .ToListAsync(cancellationToken))
            .Where(m => messagesById.ContainsKey(m.MessageDiscordId))
            .Select(m => new WrappedMeme(
                messagesById[m.MessageDiscordId], m.AttachmentDiscordId, m.ContentHash,
                m.Annotation?.Templates ?? [], m.Annotation?.Tags ?? [], m.Annotation?.Franchise, m.Annotation?.Source, m.Annotation?.ImageKind))
            .ToList();

        var botUsage = (await db.ConversationUsage.AsNoTracking()
                .Where(u => u.Conversation.GuildDiscordId == guildId)
                .Select(u => new WrappedBotUsage(
                    u.InvokerId, u.CreatedAtUtc, u.ConversationId, u.TurnIndex, u.CostUsd ?? 0,
                    (long)(u.PromptTokens ?? 0) + (u.CompletionTokens ?? 0)))
                .ToListAsync(cancellationToken))
            .Where(u => IsHuman(u.UserId))
            .ToList();

        var pollVotes = (await db.PollEvents.AsNoTracking()
                .Where(p => p.GuildDiscordId == guildId && p.EventType == PollEventType.VoteAdded)
                .Select(p => new WrappedPollVote(p.UserDiscordId, p.EventTimestampUtc))
                .ToListAsync(cancellationToken))
            .Where(p => IsHuman(p.UserId))
            .ToList();

        var emotes = await db.Emotes.AsNoTracking()
            .Where(e => e.GuildId == guild.Id)
            .Select(e => new WrappedGuildEmote(e.DiscordId, e.Name, e.IsAnimated, e.IsDeleted))
            .ToListAsync(cancellationToken);

        var nameChanges = await LoadNameChangesAsync(guildId, IsHuman, cancellationToken);
        var (presence, presenceFrom) = await LoadPresenceAsync(guildId, IsHuman, downtime, cancellationToken);

        return new WrappedDataset
        {
            LoadedAtUtc = nowUtc,
            GuildId = guildId,
            GuildName = guild.Name,
            GuildIconHash = guild.IconHash,
            Users = usersBySnowflake,
            Channels = channels,
            Emotes = emotes,
            Messages = messages,
            MessageAuthors = messageAuthors,
            Downtime = downtime,
            Reactions = reactions,
            Mentions = mentions,
            Edits = edits,
            Typing = typing,
            Memes = memes,
            Voice = voice,
            Activities = presence.Activities,
            DeviceTime = presence.DeviceTime,
            BotUsage = botUsage,
            NameChanges = nameChanges,
            PollVotes = pollVotes,
            VoiceTrackedFromUtc = voiceRows.Count == 0 ? null : voiceRows.Min(v => v.AtUtc),
            PresenceTrackedFromUtc = presenceFrom,
        };
    }

    // Keyed by the row id (messages.author_id points at it).
    private async Task<Dictionary<Guid, WrappedUser>> LoadUsersAsync(Guid guildRowId, CancellationToken cancellationToken)
    {
        var members = (await db.Members.AsNoTracking()
                .Where(m => m.GuildId == guildRowId)
                .Select(m => new { m.UserId, m.Nickname, m.JoinedAtUtc })
                .ToListAsync(cancellationToken))
            .GroupBy(m => m.UserId)
            .ToDictionary(g => g.Key, g => g.First());

        var rows = await db.Users.AsNoTracking()
            .Select(u => new { u.Id, u.DiscordId, u.Username, u.GlobalName, u.AvatarHash, u.IsBot, u.IsSystem, u.Discriminator })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            u => u.Id,
            u =>
            {
                var user = new WrappedUser(
                    u.DiscordId, u.Username, NullIfBlank(u.GlobalName), NullIfBlank(members.GetValueOrDefault(u.Id)?.Nickname),
                    u.AvatarHash, u.IsBot || u.IsSystem, members.GetValueOrDefault(u.Id)?.JoinedAtUtc);

                // What a webhook posts is a machine's too, and Discord does not always flag its
                // author as a bot. The author is no account: its discriminator is "0000", which no
                // person has, except an account that was deleted. That one stays a person.
                return u.Discriminator == WebhookDiscriminator && !user.IsDeleted ? user with { IsBot = true } : user;
            });
    }

    // Hidden = Conversation:QueryDatabase:HiddenChannelIds, the channels the assistant's database
    // tool may not read (#460), with everything under them, plus every private thread: a quote on
    // a slide must come from a place the whole server can open. Wrapped does not count there at all.
    private async Task<(Dictionary<ulong, WrappedChannel> Channels, Dictionary<Guid, ulong> ByRowId, HashSet<ulong> Hidden)>
        LoadChannelsAsync(Guid guildRowId, CancellationToken cancellationToken)
    {
        var rows = await db.Channels.AsNoTracking()
            .Where(c => c.GuildId == guildRowId)
            .Select(c => new { c.Id, c.DiscordId, c.ParentDiscordId, c.Name, c.Type, c.IsNsfw })
            .ToListAsync(cancellationToken);

        HashSet<ulong> hidden = [.. conversationOptions.Value.QueryDatabase.HiddenChannelIds];
        hidden.UnionWith(rows.Where(c => c.Type == ChannelType.PrivateThread).Select(c => c.DiscordId));
        bool grew;
        do
        {
            grew = false;
            foreach (var row in rows)
            {
                if (row.ParentDiscordId is { } parent && hidden.Contains(parent) && hidden.Add(row.DiscordId))
                    grew = true;
            }
        }
        while (grew);

        var channels = rows.ToDictionary(
            c => c.DiscordId,
            c => new WrappedChannel(
                c.DiscordId, c.Name, c.Type,
                c.Type is ChannelType.PublicThread or ChannelType.NewsThread or ChannelType.PrivateThread && c.ParentDiscordId is { } parent
                    ? parent
                    : c.DiscordId,
                c.IsNsfw));
        return (channels, rows.ToDictionary(c => c.Id, c => c.DiscordId), hidden);
    }

    // Account names from user_name_history, server nicknames from member_events. An Updated event
    // with the same nickname again (roles changed, not the name) is not a change.
    private async Task<List<WrappedNameChange>> LoadNameChangesAsync(
        ulong guildId, Func<ulong, bool> isHuman, CancellationToken cancellationToken)
    {
        var account = (await db.UserNameHistory.AsNoTracking()
                .Select(h => new { UserId = h.User.DiscordId, h.ChangedAtUtc, h.UsernameBefore, h.UsernameAfter, h.GlobalNameBefore, h.GlobalNameAfter })
                .ToListAsync(cancellationToken))
            .Select(h => h.GlobalNameBefore != h.GlobalNameAfter
                ? new WrappedNameChange(h.UserId, h.ChangedAtUtc, h.GlobalNameBefore, h.GlobalNameAfter)
                : new WrappedNameChange(h.UserId, h.ChangedAtUtc, h.UsernameBefore, h.UsernameAfter));

        var nicknames = (await db.MemberEvents.AsNoTracking()
                .Where(e => e.GuildDiscordId == guildId && e.EventType == MemberEventType.Updated
                    && e.NicknameAfter != null && e.NicknameBefore != e.NicknameAfter)
                .Select(e => new { e.UserDiscordId, e.ReceivedAtUtc, e.NicknameBefore, e.NicknameAfter })
                .ToListAsync(cancellationToken))
            .Select(e => new WrappedNameChange(e.UserDiscordId, e.ReceivedAtUtc, e.NicknameBefore, e.NicknameAfter));

        return account.Concat(nicknames)
            .Where(c => isHuman(c.UserId) && !string.IsNullOrWhiteSpace(c.After) && c.Before != c.After)
            .OrderBy(c => c.ChangedAtUtc)
            .ToList();
    }

    // Raw and unbuffered on purpose: EF's retrying execution strategy buffers a whole result set,
    // and this one is every presence event of the guild (282k rows after ten months on prod).
    // The (user_discord_id, received_at_utc) index gives the order.
    private async Task<(PresenceFacts Facts, DateTime? TrackedFromUtc)> LoadPresenceAsync(
        ulong guildId, Func<ulong, bool> isHuman, DowntimeWindows downtime, CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT user_discord_id, received_at_utc, desktop_status_after, mobile_status_after, web_status_after,
                   activities_after_json::text
            FROM presence_events
            WHERE guild_discord_id = @guild
            ORDER BY user_discord_id, received_at_utc
            """;
        command.Parameters.AddWithValue("guild", unchecked((long)guildId));

        List<PresenceRow> rows = [];
        DateTime? trackedFrom = null;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var at = DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc);
                if (trackedFrom is null || at < trackedFrom)
                    trackedFrom = at;

                var userId = unchecked((ulong)reader.GetInt64(0));
                if (!isHuman(userId))
                    continue;

                rows.Add(new PresenceRow(
                    userId, at, reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
            }
        }

        return (PresenceTimeline.Build(rows, downtime), trackedFrom);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
