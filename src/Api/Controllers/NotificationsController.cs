using Application.Administration;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Authorize]
[Route("api/notifications")]
public sealed class NotificationsController(INotices notices, ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] ListOptions options, CancellationToken token)
        => Ok(await notices.ListAsync(options, token));

    [HttpGet("unread-count")]
    public async Task<IActionResult> Count(CancellationToken token)
        => Ok(new { count = await notices.CountAsync(token) });

    [HttpPost("{id:guid}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Read(Guid id, CancellationToken token)
    {
        await sender.Send(new ReadNotices(id), token);
        return NoContent();
    }

    [HttpPost("read-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ReadAll(CancellationToken token)
    {
        await sender.Send(new ReadNotices(null), token);
        return NoContent();
    }
}
