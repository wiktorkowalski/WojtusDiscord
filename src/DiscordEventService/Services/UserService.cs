using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DSharpPlus.Entities;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services;

internal sealed class UserService(DiscordDbContext db, ILogger<UserService> logger)
{
    public async Task<UpsertResult<Guid>> UpsertUserAsync(DiscordUser user)
    {
        // Pre-query old values for the name and avatar history: the set-based upsert only does the
        // write, and on a 23505 race we have no reliable "before" to compare against.
        var existing = await db.Users
            .Where(u => u.DiscordId == user.Id)
            .Select(u => new { u.Id, u.Username, u.GlobalName, u.AvatarHash })
            .FirstOrDefaultAsync();

        // The stored row is the only "before" there is: DSharpPlus changes its cached user in place, so in
        // GuildMemberUpdated the avatar before and after are the same.
        if (existing is not null
            && (UsernameChangedForHistory(existing.Username, user.Username)
                || existing.GlobalName != user.GlobalName
                || existing.AvatarHash != user.AvatarHash))
        {
            return await UpdateUserWithHistoryAsync(user);
        }

        return await UpsertUserUnchangedAsync(user);
    }

    // Case-only username differences are not name changes: Discord usernames are lowercase-only
    // post-migration, but system users (e.g. Clyde) come back as "Clyde" from one API surface and
    // "clyde" from another, which otherwise flips a history-row pair on every backfill run (#297).
    // The latest casing is still persisted; only the history trigger ignores case. GlobalName is a
    // display name where casing is a deliberate user choice, so it stays case-sensitive.
    private static bool UsernameChangedForHistory(string? oldUsername, string? newUsername) =>
        !string.Equals(oldUsername, newUsername, StringComparison.OrdinalIgnoreCase);

    // The user update and its history rows in one statement, so they land together and no caller's staged entity
    // is flushed. Raw SQL because LINQ has no row lock: the lock makes a second event with the same change
    // (GUILD_MEMBER_UPDATE and PRESENCE_UPDATE) wait, read the new values as its "before" and add no history row.
    // NO KEY, because a plain FOR UPDATE also blocks the foreign key check of every new message of this user.
    // The username rule is UsernameChangedForHistory.
    private async Task<UpsertResult<Guid>> UpdateUserWithHistoryAsync(DiscordUser user)
    {
        var discordId = (long)user.Id;
        var (username, globalName, avatarHash) = (user.Username, user.GlobalName, user.AvatarHash);
        var now = DateTime.UtcNow;

        var rows = await db.Database.SqlQuery<StoredUserRow>($"""
            WITH old AS (
                SELECT id, username, global_name, avatar_hash FROM users WHERE discord_id = {discordId} FOR NO KEY UPDATE
            ), updated AS (
                UPDATE users u
                SET username = {username}, global_name = {globalName}, discriminator = {user.Discriminator},
                    avatar_hash = {avatarHash}, last_updated_utc = {now}
                FROM old WHERE u.id = old.id
            ), names AS (
                INSERT INTO user_name_history (user_id, username_before, username_after, global_name_before, global_name_after, changed_at_utc)
                SELECT id,
                       CASE WHEN lower(username) <> lower({username}) THEN username END,
                       CASE WHEN lower(username) <> lower({username}) THEN {username} END,
                       CASE WHEN global_name IS DISTINCT FROM {globalName} THEN global_name END,
                       CASE WHEN global_name IS DISTINCT FROM {globalName} THEN {globalName} END,
                       {now}
                FROM old WHERE lower(username) <> lower({username}) OR global_name IS DISTINCT FROM {globalName}
            ), avatars AS (
                INSERT INTO user_avatar_history (user_id, avatar_hash_before, avatar_hash_after, changed_at_utc)
                SELECT id, avatar_hash, {avatarHash}, {now} FROM old WHERE avatar_hash IS DISTINCT FROM {avatarHash}
            )
            SELECT id, username, global_name, avatar_hash FROM old
            """).ToListAsync();

        if (rows is not [var old])
        {
            logger.LogError("User upsert lost the row for user {UserId} after detecting a name or avatar change", user.Id);
            return UpsertResult<Guid>.Failure($"User upsert lost the row for DiscordId={user.Id}");
        }

        if (old.AvatarHash != avatarHash)
            logger.LogInformation("Avatar changed for {UserId}: {OldAvatarHash} → {NewAvatarHash}", user.Id, old.AvatarHash, avatarHash);

        var usernameChanged = UsernameChangedForHistory(old.Username, username);
        var globalNameChanged = old.GlobalName != globalName;
        if (usernameChanged || globalNameChanged)
            logger.LogInformation(
                "User name changed for {UserId}: username {OldUsername} → {NewUsername}, global name {OldGlobalName} → {NewGlobalName}",
                user.Id,
                usernameChanged ? old.Username : "(unchanged)",
                usernameChanged ? username : "(unchanged)",
                globalNameChanged ? old.GlobalName : "(unchanged)",
                globalNameChanged ? globalName : "(unchanged)");

        return UpsertResult<Guid>.Success(old.Id);
    }

    private sealed record StoredUserRow(Guid Id, string Username, string? GlobalName, string? AvatarHash);

    // No change of a name or the avatar (or a brand-new user): a single set-based upsert. One statement, race-safe
    // insert-or-update, and — unlike SaveChanges — it never flushes a caller's staged entities.
    private async Task<UpsertResult<Guid>> UpsertUserUnchangedAsync(DiscordUser user)
    {
        var id = await db.Users.UpsertAsync(
            u => u.DiscordId == user.Id,
            s => s
                .SetProperty(u => u.Username, user.Username)
                .SetProperty(u => u.GlobalName, user.GlobalName)
                .SetProperty(u => u.Discriminator, user.Discriminator)
                .SetProperty(u => u.AvatarHash, user.AvatarHash),
            () => new UserEntity
            {
                DiscordId = user.Id,
                Username = user.Username,
                GlobalName = user.GlobalName,
                Discriminator = user.Discriminator,
                AvatarHash = user.AvatarHash,
                IsBot = user.IsBot,
                IsSystem = user.IsSystem ?? false
            },
            u => u.Id);

        if (id == Guid.Empty)
        {
            logger.LogError("User upsert lost the row for user {UserId} after upsert", user.Id);
            return UpsertResult<Guid>.Failure($"User upsert lost the row for DiscordId={user.Id}");
        }

        return UpsertResult<Guid>.Success(id);
    }

    public async Task UpsertMemberAsync(DiscordMember member)
    {
        var userResult = await UpsertUserAsync(member);

        // User Guid comes back from the upsert; the guild must already exist (we don't upsert it here).
        var guildId = await db.Guilds
            .Where(g => g.DiscordId == member.Guild.Id)
            .Select(g => g.Id)
            .FirstOrDefaultAsync();

        if (!userResult.IsSuccess || guildId == Guid.Empty)
        {
            logger.LogError("Cannot upsert member {MemberId} in guild {GuildId}: user resolved {UserResolved}, guild resolved {GuildResolved}",
                member.Id, member.Guild.Id, userResult.IsSuccess, guildId != Guid.Empty);
            return;
        }

        var userId = userResult.Value;

        await db.Members.UpsertAsync(
            m => m.UserId == userId && m.GuildId == guildId,
            s => s
                .SetProperty(m => m.Nickname, member.Nickname)
                .SetProperty(m => m.GuildAvatarHash, member.GuildAvatarHash)
                .SetProperty(m => m.PremiumSinceUtc, member.PremiumSince != null ? member.PremiumSince.Value.UtcDateTime : (DateTime?)null)
                .SetProperty(m => m.IsDeafened, member.IsDeafened == true)
                .SetProperty(m => m.IsMuted, member.IsMuted == true)
                .SetProperty(m => m.IsPending, member.IsPending == true)
                .SetProperty(m => m.TimeoutUntilUtc, member.CommunicationDisabledUntil != null ? member.CommunicationDisabledUntil.Value.UtcDateTime : (DateTime?)null),
            () => new MemberEntity
            {
                UserId = userId,
                GuildId = guildId,
                Nickname = member.Nickname,
                GuildAvatarHash = member.GuildAvatarHash,
                JoinedAtUtc = member.JoinedAt.UtcDateTime,
                PremiumSinceUtc = member.PremiumSince?.UtcDateTime,
                IsDeafened = member.IsDeafened == true,
                IsMuted = member.IsMuted == true,
                IsPending = member.IsPending == true,
                TimeoutUntilUtc = member.CommunicationDisabledUntil?.UtcDateTime
            },
            m => m.Id);
    }
}
