using Application.Administration;
using Domain.Accounts;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class ModerationController(IModeration moderation, ISender sender) : ControllerBase
{
    [HttpPost("reports")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<IActionResult> Submit(ReportInput input, CancellationToken token)
        => StatusCode(201, new { id = await sender.Send(new SubmitReport(input), token) });

    [Authorize(Roles = AccountRoles.Administrators)]
    [HttpGet("admin/reports")]
    public async Task<IActionResult> List([FromQuery] ListOptions options, bool closed, CancellationToken token)
        => Ok(await moderation.ListAsync(options, closed, token));

    [Authorize(Roles = AccountRoles.Administrators)]
    [HttpPost("admin/reports/{id:guid}/decision")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Decide(Guid id, Decision input, CancellationToken token)
    {
        await sender.Send(new DecideReport(id, input), token);
        return NoContent();
    }

    [Authorize(Roles = AccountRoles.Administrators)]
    [HttpPost("admin/quizzes/{id:guid}/moderate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Moderate(Guid id, Decision input, CancellationToken token)
    {
        await sender.Send(new ModerateQuiz(id, input), token);
        return NoContent();
    }

    [HttpPost("quizzes/{id:guid}/review")]
    [HttpDelete("quizzes/{id:guid}/review")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Review(Guid id, CancellationToken token)
    {
        await sender.Send(new RequestReview(id, HttpMethods.IsDelete(Request.Method)), token);
        return NoContent();
    }
}
