using System.ComponentModel.DataAnnotations;
using Application.Administration;
using Domain.Accounts;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Authorize]
[Route("api/category-proposals")]
public sealed class CategoryProposalsController(ICategoryProposals proposals, ISender sender) : ControllerBase
{
    public sealed record Suggestion([Required, MaxLength(255)] string Name);
    public sealed record Review([Required] string Decision, Guid? CategoryId, [MaxLength(1000)] string? Reason);

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<IActionResult> Submit(Suggestion input, CancellationToken token)
        => StatusCode(201, new { id = await sender.Send(new ProposeCategory(input.Name), token) });

    [HttpGet]
    public async Task<IActionResult> Mine([FromQuery] ListOptions options, string? status, CancellationToken token)
        => Ok(await proposals.ListAsync(options, status, true, token));

    [Authorize(Roles = AccountRoles.Administrators)]
    [HttpGet("/api/admin/category-proposals")]
    public async Task<IActionResult> List([FromQuery] ListOptions options, string? status, CancellationToken token)
        => Ok(await proposals.ListAsync(options, status, false, token));

    [Authorize(Roles = AccountRoles.Administrators)]
    [HttpPost("/api/admin/category-proposals/{id:guid}/review")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Decide(Guid id, Review input, CancellationToken token)
    {
        await sender.Send(new ReviewCategory(id, input.Decision, input.CategoryId, input.Reason), token);
        return NoContent();
    }
}
