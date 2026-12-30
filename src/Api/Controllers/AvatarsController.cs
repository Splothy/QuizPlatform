using Application.Administration;
using Domain.Accounts;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/admin/avatars")]
public sealed class AvatarsController(IAvatarCatalog catalog, ISender sender) : ControllerBase
{
    [AllowAnonymous, HttpGet("/api/avatars")]
    public async Task<IActionResult> Available([FromQuery] ListOptions options, string? kind, CancellationToken token)
        => Ok(await catalog.ListAsync(options, kind, false, token));

    [Authorize(Roles = AccountRoles.Administrators), HttpGet]
    public async Task<IActionResult> List([FromQuery] ListOptions options, string? kind, CancellationToken token)
        => Ok(await catalog.ListAsync(options, kind, true, token));

    [Authorize(Roles = AccountRoles.Administrators), HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(AvatarInput input, CancellationToken token)
        => StatusCode(201, new { id = await sender.Send(new SaveAvatar(null, input), token) });

    [Authorize(Roles = AccountRoles.Administrators), HttpPut("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Edit(Guid id, AvatarInput input, CancellationToken token)
    {
        await sender.Send(new SaveAvatar(id, input), token);
        return NoContent();
    }

    [Authorize(Roles = AccountRoles.Administrators), HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken token)
    {
        await sender.Send(new DeleteAvatar(id), token);
        return NoContent();
    }
}
