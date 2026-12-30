using Application.Accounts.Commands;
using Domain.Accounts;
using Application.Administration;
using Application.Accounts;
using MediatR;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Authorize(Roles = AccountRoles.Administrators)]
[Route("api/admin/users")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminUsersController(IAccountAccess accounts, IAdminQueries queries, ISender sender) : ControllerBase
{
    [HttpPost, EnableRateLimiting("auth")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Invite(InviteInput input,
        CancellationToken token)
    {
        var result = await sender.Send(new InviteUser(input), token);
        return result.Status switch
        {
            AccountStatus.Sent => Accepted(new { result.RequestId }),
            AccountStatus.Conflict => Conflict(),
            AccountStatus.RetryLater => StatusCode(429),
            AccountStatus.MailUnavailable => StatusCode(503),
            _ => BadRequest()
        };
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] ListOptions options, string? role, string? status,
        CancellationToken token) => Ok(await queries.UsersAsync(options, role, status, token));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<UserRow>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken token) => Ok(await queries.UserAsync(id, token));

    [HttpPut("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Edit(Guid id, ProfileInput request, CancellationToken token)
    {
        await sender.Send(new EditUser(id, request), token);
        return NoContent();
    }

    [HttpPost("{id:guid}/block")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Block(Guid id, BlockInput request, CancellationToken token)
    {
        await sender.Send(new BlockUser(id, request), token);
        return NoContent();
    }

    [HttpPost("{id:guid}/unblock")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Unblock(Guid id, CancellationToken token)
    {
        await sender.Send(new UnblockUser(id), token);
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken token)
    {
        await sender.Send(new DeleteUser(id), token);
        return NoContent();
    }

    [HttpPost("{id:guid}/restore")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Restore(Guid id, CancellationToken token)
    {
        await sender.Send(new RestoreUser(id), token);
        return NoContent();
    }

    [HttpPut("{id:guid}/limits")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Limits(Guid id, Limits request, CancellationToken token)
    {
        await sender.Send(new SetUserLimits(id, request), token);
        return NoContent();
    }

    [HttpDelete("{id:guid}/limits")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ResetLimits(Guid id, CancellationToken token)
    {
        await sender.Send(new SetUserLimits(id, new()), token);
        return NoContent();
    }

    [HttpGet("{id:guid}/role")]
    public async Task<IActionResult> GetRole(Guid id)
    {
        var role = await accounts.GetRoleAsync(id);
        return role == null ? NotFound() : Ok(new { id, role });
    }

    [Authorize(Roles = AccountRoles.SuperAdmin)]
    [HttpPut("{id:guid}/role")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> SetRole(Guid id, ChangeRoleDto request, CancellationToken token)
    {
        return await sender.Send(new ChangeRole(id, request.Role), token) ? NoContent() : Conflict();
    }

    public sealed record ChangeRoleDto(string Role);
}
