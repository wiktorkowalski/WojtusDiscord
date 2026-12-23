using DSharpPlus.Entities;

namespace DiscordEventService.Infrastructure;

internal static class DiscordRoleExtensions
{
    // DiscordPermissions has no numeric form; its text is the number that Discord sends.
    public static long PermissionBits(this DiscordRole role) =>
        long.TryParse(role.Permissions.ToString(), out var bits) ? bits : 0;
}
