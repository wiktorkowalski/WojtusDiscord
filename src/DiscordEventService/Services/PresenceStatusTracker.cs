using System.Runtime.CompilerServices;
using DSharpPlus;
using DSharpPlus.Entities;

namespace DiscordEventService.Services;

// DiscordUserStatus per client; 0 = offline.
internal readonly record struct DeviceStatuses(int Desktop, int Mobile, int Web);

// Discord leaves a closed client out of client_status. DSharpPlus merges each update into its cached
// presence, so a missing client keeps its old status there, and the copy it hands out as
// PresenceBefore has no ClientStatus at all. So the last statuses live here, and every read empties
// the cached object: the next update then fills only what Discord sent.
internal sealed class PresenceStatusTracker
{
    private readonly Lock _gate = new();
    private readonly Dictionary<ulong, DeviceStatuses> _last = [];

    // Not the same as no device: somebody can be online on a console, which has no field here.
    public static bool IsOffline(DiscordPresence? presence) =>
        presence is null || presence.Status == DiscordUserStatus.Offline;

    public (DeviceStatuses Before, DeviceStatuses After) Observe(ulong userId, DiscordPresence? presence)
    {
        lock (_gate)
        {
            var before = _last.GetValueOrDefault(userId);
            var after = Read(presence, before);
            _last[userId] = after;
            if (presence?.ClientStatus is not null)
                SetClientStatus(presence, null);
            return (before, after);
        }
    }

    public void Seed(DiscordGuild guild)
    {
        foreach (var member in guild.Members.Values)
        {
            if (member.Presence is { } presence)
                Observe(member.Id, presence);
        }
    }

    private static DeviceStatuses Read(DiscordPresence? presence, DeviceStatuses last)
    {
        if (IsOffline(presence))
            return default;

        // Null = already read, and nothing new came since.
        return presence!.ClientStatus is { } clients
            ? new DeviceStatuses(Value(clients.Desktop), Value(clients.Mobile), Value(clients.Web))
            : last;
    }

    private static int Value(Optional<DiscordUserStatus> status) =>
        status.HasValue ? (int)status.Value : (int)DiscordUserStatus.Offline;

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_ClientStatus")]
    private static extern void SetClientStatus(DiscordPresence presence, DiscordClientStatus? value);
}
