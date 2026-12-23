using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using Microsoft.EntityFrameworkCore;

namespace DiscordEventService.Services;

internal static class ActivityTracker
{
    // Brings the user's open activities rows in line with the current presence. The caller saves.
    // before = what the previous presence said, null when it is unknown. A row that is open but not in
    // it missed its stop, so it ends when it was last seen, not now.
    // canEnd = false when an empty list does not prove that the user runs nothing.
    public static async Task<int> ApplyAsync(
        DiscordDbContext db, Guid userId, Guid? guildId,
        IReadOnlyList<ActivitySnapshot>? before, IReadOnlyList<ActivitySnapshot> after, bool canEnd, DateTime now)
    {
        var open = await db.Activities.Where(a => a.UserId == userId && a.IsActive).ToListAsync();
        List<ActivitySnapshot> toStart = [.. after];

        foreach (var row in open)
        {
            var current = toStart.FirstOrDefault(a => a.IsSameActivity(row));
            if (current is not null)
            {
                toStart.Remove(current);
                current.CopyTo(row);
                row.LastSeenAtUtc = now;
            }
            else if (canEnd)
            {
                var endedNow = before?.Any(b => b.IsSameActivity(row)) == true;
                row.IsActive = false;
                row.EndedAtUtc = endedNow ? now : row.LastSeenAtUtc;
                row.LastSeenAtUtc = row.EndedAtUtc.Value;
            }
        }

        foreach (var activity in toStart)
        {
            var row = new ActivityEntity
            {
                UserId = userId,
                GuildId = guildId,
                ActivityType = activity.Type,
                Name = activity.Name,
                IsActive = true,
                FirstSeenAtUtc = now,
                LastSeenAtUtc = now
            };
            activity.CopyTo(row);
            db.Activities.Add(row);
        }

        return toStart.Count;
    }
}
