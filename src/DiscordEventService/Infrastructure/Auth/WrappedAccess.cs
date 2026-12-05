using System.Security.Claims;
using DiscordEventService.Configuration;
using Microsoft.Extensions.Options;

namespace DiscordEventService.Infrastructure.Auth;

// Who may open Wojtuś Wrapped, and whose personal story. The one place that decides it: the
// Wrapped policy, /auth/me and the controller all ask here.
public interface IWrappedAccess
{
    // The premiere is behind us: every member of the guild gets in.
    bool IsOpenToMembers { get; }

    // Somebody other than its owner can open a personal story: an admin, while the preview is on.
    // Unless configured, it is on until the premiere and off from it on.
    bool AdminPreview { get; }

    // Null = this user does not get to see Wrapped at all.
    WrappedViewer? Viewer(ClaimsPrincipal user);
}

// UserId null = the ops key or Auth:Mode=Disabled: an admin with no Discord account behind it.
public sealed record WrappedViewer(ulong? UserId, bool SeesEveryone)
{
    // A personal story is its owner's. Anybody else needs SeesEveryone.
    public bool MayOpen(ulong memberId) => SeesEveryone || UserId == memberId;
}

internal sealed class WrappedAccess(IOptionsMonitor<WrappedOptions> wrapped, IOptions<AuthOptions> auth, TimeProvider time) : IWrappedAccess
{
    // Read on every request, so the premiere needs no restart at its minute.
    public bool IsOpenToMembers => wrapped.CurrentValue.Premiere is { } premiere && time.GetUtcNow() >= premiere;

    public bool AdminPreview => wrapped.CurrentValue.AdminPreview ?? !IsOpenToMembers;

    public WrappedViewer? Viewer(ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true)
            return null;

        var id = DashboardAuth.UserId(user);
        if (DashboardAuth.IsAdmin(user, auth.Value))
            return new WrappedViewer(id, AdminPreview);

        return IsOpenToMembers && id is not null && user.HasClaim(DashboardAuth.MemberClaim, "true")
            ? new WrappedViewer(id, SeesEveryone: false)
            : null;
    }
}
