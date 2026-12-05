using DiscordEventService.Dtos;
using DiscordEventService.Infrastructure.Auth;
using DiscordEventService.Services.Wrapped;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DiscordEventService.Controllers;

// Wojtuś Wrapped: the yearly recap. Admin only while it is being built: a personal story holds
// one member's habits and quotes, and until members can open their own (and only their own)
// nobody else gets to read any.
[ApiController]
[Route("api/wrapped")]
[Authorize(Policy = DashboardAuth.AdminPolicy)]
public sealed class WrappedController(IWrappedService wrapped) : ControllerBase
{
    // The guild, the years with data and the period to open first.
    [HttpGet]
    [ProducesResponseType<WrappedIndexDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WrappedIndexDto>> Index(CancellationToken ct) =>
        await wrapped.GetIndexAsync(ct) is { } index ? index : NotFound();

    // The server's story of a period: a year ("2026") or the whole history ("all").
    [HttpGet("{period}")]
    [ProducesResponseType<WrappedServerDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WrappedServerDto>> Server(string period, CancellationToken ct) =>
        await wrapped.GetServerAsync(period, ct) is { } story ? story : NotFound();

    // One member's story of a period.
    [HttpGet("{period}/members/{discordId}")]
    [ProducesResponseType<WrappedPersonalDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WrappedPersonalDto>> Member(string period, ulong discordId, CancellationToken ct) =>
        await wrapped.GetPersonalAsync(period, discordId, ct) is { } story ? story : NotFound();
}
