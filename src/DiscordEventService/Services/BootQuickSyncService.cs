using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Data.Entities.Events;
using DSharpPlus;
using DSharpPlus.Entities;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services;

internal sealed class BootQuickSyncService(
    IServiceScopeFactory scopeFactory,
    DiscordClient discordClient,
    PresenceStatusTracker presenceStatuses,
    ILogger<BootQuickSyncService> logger)
{
    // Per-channel recent-message fetch depth for the boot quick-sync.
    private const int RecentMessagesPerChannel = 50;

    public async Task SyncAsync(ulong guildId)
    {
        logger.LogInformation("Boot quick-sync starting for guild {GuildId}", guildId);

        var guild = await discordClient.GetGuildAsync(guildId);
        var messagesInserted = await SyncRecentMessagesAsync(guild);
        var (presenceSnapshots, activitiesInserted) = await SyncPresencesAsync(guild);

        logger.LogInformation(
            "Boot quick-sync completed for guild {GuildId}: {MessageCount} messages, {PresenceSnapshotCount} presence snapshots, {NewActivityCount} new activities",
            guildId, messagesInserted, presenceSnapshots, activitiesInserted);
    }

    // For a gap that a backfill covers: the backfill brings the messages back, but not who is online.
    public async Task SnapshotPresencesAsync(ulong guildId)
    {
        var guild = await discordClient.GetGuildAsync(guildId);
        var (presenceSnapshots, activitiesInserted) = await SyncPresencesAsync(guild);

        logger.LogInformation(
            "Presence snapshot completed for guild {GuildId}: {PresenceSnapshotCount} presence snapshots, {NewActivityCount} new activities",
            guildId, presenceSnapshots, activitiesInserted);
    }

    private async Task<int> SyncRecentMessagesAsync(DiscordGuild guild)
    {
        var channels = await guild.GetChannelsAsync();
        var textChannels = channels
            .Where(c => c.Type is DiscordChannelType.Text or DiscordChannelType.News)
            .ToList();

        var totalInserted = 0;

        foreach (var channel in textChannels)
        {
            try
            {
                totalInserted += await SyncChannelMessagesAsync(guild, channel);
            }
            catch (DSharpPlus.Exceptions.UnauthorizedException)
            {
                logger.LogWarning("Quick-sync: no permission to read channel {ChannelId}, skipping", channel.Id);
            }
            catch (DSharpPlus.Exceptions.NotFoundException)
            {
                logger.LogWarning("Quick-sync: channel {ChannelId} not found, skipping", channel.Id);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Quick-sync: failed to sync messages for channel {ChannelId}, continuing", channel.Id);
            }
        }

        return totalInserted;
    }

    private async Task<int> SyncChannelMessagesAsync(DiscordGuild guild, DiscordChannel channel)
    {
        List<DiscordMessage> messages = [];
        await foreach (var msg in channel.GetMessagesAsync(RecentMessagesPerChannel))
            messages.Add(msg);

        if (messages.Count == 0) return 0;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DiscordDbContext>();
        var userService = scope.ServiceProvider.GetRequiredService<UserService>();
        var guildUpsert = scope.ServiceProvider.GetRequiredService<GuildUpsertService>();
        var channelUpsert = scope.ServiceProvider.GetRequiredService<ChannelUpsertService>();

        // A failed upsert must not flow Guid.Empty into backfilled message FKs (#292);
        // skip the channel — the caller logs per-channel and continues the sweep.
        var guildResult = await guildUpsert.UpsertGuildAsync(guild);
        if (!guildResult.IsSuccess)
        {
            logger.LogWarning("Quick-sync: guild FK unresolved for channel {ChannelId} ({Reason}), skipping", channel.Id, guildResult.FailureReason);
            return 0;
        }

        var guildId = guildResult.Value;
        var channelResult = await channelUpsert.UpsertChannelAsync(channel, guildId);
        if (!channelResult.IsSuccess)
        {
            logger.LogWarning("Quick-sync: channel FK unresolved for channel {ChannelId} ({Reason}), skipping", channel.Id, channelResult.FailureReason);
            return 0;
        }

        var channelId = channelResult.Value;

        var existingDiscordIds = await db.Messages
            .Where(m => messages.Select(msg => msg.Id).Contains(m.DiscordId))
            .Select(m => m.DiscordId)
            .ToListAsync();
        var existingSet = existingDiscordIds.ToHashSet();

        var newMessages = messages.Where(m => !existingSet.Contains(m.Id) && m.Author is not null).ToList();
        if (newMessages.Count == 0) return 0;

        var uniqueAuthors = newMessages.Select(m => m.Author!).DistinctBy(a => a.Id).ToList();
        foreach (var author in uniqueAuthors)
            await userService.UpsertUserAsync(author);

        var authorDiscordIds = newMessages.Select(m => m.Author!.Id).Distinct().ToList();
        var authorLookup = await db.Users
            .Where(u => authorDiscordIds.Contains(u.DiscordId))
            .ToDictionaryAsync(u => u.DiscordId, u => u.Id);

        var inserted = 0;
        foreach (var message in newMessages)
        {
            if (!authorLookup.TryGetValue(message.Author!.Id, out var authorId))
                continue;

            if (await InsertBackfilledMessageAsync(db, guild, channel, message, guildId, channelId, authorId))
                inserted++;
        }

        return inserted;
    }

    // Insert-or-ignore per message: the caller's existingSet pre-check filters known rows;
    // this guards the race where a live MessageCreated inserts the same message during boot.
    // On conflict we skip the backfilled event (the live path logs its own Created event)
    // and don't count it.
    private static async Task<bool> InsertBackfilledMessageAsync(
        DiscordDbContext db,
        DiscordGuild guild,
        DiscordChannel channel,
        DiscordMessage message,
        Guid guildId,
        Guid channelId,
        Guid authorId)
    {
        var attachmentsJson = MessageJson.Attachments(message.Attachments);
        var embedsJson = MessageJson.Embeds(message.Embeds);

        var (_, inserted) = await db.Messages.GetOrInsertAsync(
            m => m.DiscordId == message.Id,
            () => new MessageEntity
            {
                DiscordId = message.Id,
                ChannelId = channelId,
                GuildId = guildId,
                AuthorId = authorId,
                Content = string.IsNullOrEmpty(message.Content) ? null : message.Content,
                ReplyToDiscordId = message.ReferencedMessage?.Id,
                HasAttachments = message.Attachments.Count > 0,
                HasEmbeds = message.Embeds.Count > 0,
                AttachmentsJson = attachmentsJson,
                EmbedsJson = embedsJson,
                Flags = (int)(message.Flags ?? 0),
                CreatedAtUtc = message.Timestamp.UtcDateTime,
                EditedAtUtc = message.EditedTimestamp?.UtcDateTime
            });

        if (!inserted) return false;

        db.MessageEvents.Add(new MessageEventEntity
        {
            MessageDiscordId = message.Id,
            ChannelDiscordId = channel.Id,
            AuthorDiscordId = message.Author!.Id,
            GuildDiscordId = guild.Id,
            EventType = MessageEventType.Backfilled,
            Content = string.IsNullOrEmpty(message.Content) ? null : message.Content,
            HasAttachments = message.Attachments.Count > 0,
            HasEmbeds = message.Embeds.Count > 0,
            ReplyToMessageDiscordId = message.ReferencedMessage?.Id,
            AttachmentsJson = attachmentsJson,
            EmbedsJson = embedsJson,
            EventTimestampUtc = message.Timestamp.UtcDateTime,
            ReceivedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        return true;
    }

    private async Task<(int presenceSnapshots, int activitiesInserted)> SyncPresencesAsync(DiscordGuild guild)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DiscordDbContext>();
        var userService = scope.ServiceProvider.GetRequiredService<UserService>();

        var presenceSnapshots = 0;
        var activitiesInserted = 0;
        var now = DateTime.UtcNow;

        var guildGuid = await db.Guilds
            .Where(g => g.DiscordId == guild.Id)
            .Select(g => (Guid?)g.Id)
            .FirstOrDefaultAsync();

        if (guildGuid is null) return (0, 0);

        List<DiscordMember> members = [];
        await foreach (var member in guild.GetAllMembersAsync())
            members.Add(member);

        foreach (var member in members)
        {
            try
            {
                var newActivities = await SnapshotMemberPresenceAsync(db, userService, guild, member, guildGuid.Value, now);
                if (newActivities is null) continue;

                presenceSnapshots++;
                activitiesInserted += newActivities.Value;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Quick-sync: failed to snapshot presence for member {MemberId}, continuing", member.Id);
                // The rejected rows must not fail the save of every later member too.
                db.ChangeTracker.Clear();
            }
        }

        return (presenceSnapshots, activitiesInserted);
    }

    // Returns the number of newly-started activities, or null when no snapshot was taken: the member is
    // offline and the table knows it, or their user row couldn't be upserted.
    private async Task<int?> SnapshotMemberPresenceAsync(
        DiscordDbContext db,
        UserService userService,
        DiscordGuild guild,
        DiscordMember member,
        Guid guildGuid,
        DateTime now)
    {
        var presence = member.Presence;
        var (_, after) = presenceStatuses.Observe(member.Id, presence);
        var isOffline = PresenceStatusTracker.IsOffline(presence);
        var before = default(DeviceStatuses);
        if (isOffline)
        {
            // Went offline while the bot was down. No event tells it, so without this row the member
            // stays online until the next time they come back.
            var last = await LastStoredPresenceAsync(db, guild.Id, member.Id);
            // A console player has no device but does have a game.
            if (last is null || (last.Statuses == default && last.ActivitiesJson is null)) return null;
            before = last.Statuses;
        }

        var userResult = await userService.UpsertUserAsync(member);
        if (!userResult.IsSuccess) return null;

        var activities = isOffline ? [] : ActivitySnapshot.FromAll(presence?.Activities);
        db.PresenceEvents.Add(new PresenceEventEntity
        {
            UserDiscordId = member.Id,
            GuildDiscordId = guild.Id,
            EventType = PresenceEventType.BootSnapshot,
            DesktopStatusBefore = before.Desktop,
            MobileStatusBefore = before.Mobile,
            WebStatusBefore = before.Web,
            DesktopStatusAfter = after.Desktop,
            MobileStatusAfter = after.Mobile,
            WebStatusAfter = after.Web,
            ActivitiesAfterJson = ActivitySnapshot.Serialize(activities),
            EventTimestampUtc = now,
            ReceivedAtUtc = now
        });

        var activitiesInserted = await ActivityTracker.ApplyAsync(
            db, userResult.Value, guildGuid, before: null, activities, canEnd: true, now);

        await db.SaveChangesAsync();
        return activitiesInserted;
    }

    private static async Task<StoredPresence?> LastStoredPresenceAsync(DiscordDbContext db, ulong guildId, ulong userId) =>
        await db.PresenceEvents
            .Where(p => p.UserDiscordId == userId && p.GuildDiscordId == guildId)
            .OrderByDescending(p => p.ReceivedAtUtc)
            .Select(p => new StoredPresence(
                new DeviceStatuses(p.DesktopStatusAfter, p.MobileStatusAfter, p.WebStatusAfter), p.ActivitiesAfterJson))
            .FirstOrDefaultAsync();

    private sealed record StoredPresence(DeviceStatuses Statuses, string? ActivitiesJson);
}
