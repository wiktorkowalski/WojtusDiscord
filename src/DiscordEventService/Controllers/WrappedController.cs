using DiscordEventService.Dtos;
using DiscordEventService.Infrastructure.Auth;
using DiscordEventService.Services.Wrapped;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DiscordEventService.Controllers;

// Wojtuś Wrapped: the yearly recap. The Wrapped policy lets an admin in, and from the premiere
// (Wrapped:PremiereUtc) every member of the guild. The server's story is the same for everybody
// who gets in. A personal story holds one member's habits and quotes: it is its owner's, and
// nobody else opens it, except an admin while Wrapped:AdminPreview is on.
[ApiController]
[Route("api/wrapped")]
[Authorize(Policy = DashboardAuth.WrappedPolicy)]
public sealed class WrappedController(IWrappedService wrapped, IWrappedAccess access) : ControllerBase
{
    // The guild, the years with data, the period to open first and what this viewer may open.
    [HttpGet]
    [ProducesResponseType<WrappedIndexDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WrappedIndexDto>> Index(CancellationToken ct)
    {
        var viewer = access.Viewer(User);
        var granted = new WrappedAccessDto(access.IsOpenToMembers, viewer?.SeesEveryone == true, !access.AdminPreview);
        return await wrapped.GetIndexAsync(granted, ct) is { } index ? index : NotFound();
    }

    // The server's story of a period: a year ("2026") or the whole history ("all").
    [HttpGet("{period}")]
    [ProducesResponseType<WrappedServerDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WrappedServerDto>> Server(string period, CancellationToken ct) =>
        await wrapped.GetServerAsync(period, ct) is { } story ? story : NotFound();

    // One member's story of a period. 403 for somebody else's, whether that member exists or not,
    // so the answer tells nothing about who has a story.
    [HttpGet("{period}/members/{discordId}")]
    [ProducesResponseType<WrappedPersonalDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WrappedPersonalDto>> Member(string period, ulong discordId, CancellationToken ct)
    {
        if (access.Viewer(User)?.MayOpen(discordId) != true)
            return Forbid();

        return await wrapped.GetPersonalAsync(period, discordId, ct) is { } story ? story : NotFound();
    }
}
