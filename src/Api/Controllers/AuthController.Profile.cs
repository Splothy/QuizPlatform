using System.Security.Claims;
using Api.Dtos.Accounts;
using Api.Modules;
using Application.Accounts;
using Application.Accounts.Commands;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

public sealed partial class AuthController
{
    [AllowAnonymous, HttpPost("nickname-suggestion")]
    public async Task<IActionResult> SuggestNickname(SuggestNicknameDto input,
        [FromServices] IAccountManagement accounts, CancellationToken token)
        => Ok(new { nickname = await accounts.SuggestAsync(input.FirstName, token) });

    [Authorize, HttpPut("me")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> EditProfile(UpdateProfile input, CancellationToken token)
        => Result(await sender.Send(input, token));

    [Authorize, HttpPost("me/email")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> RequestEmail(ChangeEmailDto input, CancellationToken token)
    {
        var proof = await ProofAsync(input.Proof, "email-change");
        if (proof == null) return Unauthorized();
        return Result(await sender.Send(new RequestEmailChange(cookies.Current.Session.Id, input.NewEmail, proof), token));
    }

    [Authorize, HttpPost("me/email/confirm")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailDto input, CancellationToken token)
        => await EndSessionsAsync(await sender.Send(new ConfirmEmailChange(cookies.Current.Session.Id,
            input.RequestId, input.OldCode, input.NewCode), token));

    [Authorize, HttpGet("me/deletion")]
    public async Task<IActionResult> Deletion([FromServices] IAccountManagement accounts, CancellationToken token)
        => Ok(await accounts.PreviewAsync(token));

    [Authorize, HttpPost("me/delete")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteAccount(DeleteAccountDto input, CancellationToken token)
    {
        if (!input.Confirm) return BadRequest();
        if (cookies.IsSuperAdmin) return Forbid();
        var proof = await ProofAsync(input.Proof, "delete");
        if (proof == null) return Unauthorized();
        return await EndSessionsAsync(await sender.Send(new DeleteMyAccount(cookies.Current.Session.Id, proof), token));
    }

    [AllowAnonymous, HttpPost("restore")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RestoreAccount(RestoreAccountDto input, CancellationToken token)
    {
        if (User.Identity?.IsAuthenticated == true) return Conflict();
        var proof = await ProofAsync(input.Proof, "restore");
        if (proof == null) return Unauthorized();
        return Result(await sender.Send(new RestoreMyAccount(input.Email, proof), token));
    }

    private async Task<AccountProof?> ProofAsync(AccountProofDto proof, string mode)
    {
        if (proof.Password != null) return new(proof.Password, null, proof.Code, proof.Recovery);
        var ticket = await HttpContext.AuthenticateAsync(AccountCookies.External);
        if (!ticket.Succeeded || ticket.Properties!.Items["mode"] != mode ||
            mode != "restore" && ticket.Properties.Items["sid"] != cookies.Current.Session.Id.ToString() ||
            ticket.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) is not { } subject ||
            !bool.TryParse(ticket.Principal.FindFirstValue("verified"), out var verified) || !verified)
            return null;
        await HttpContext.SignOutAsync(AccountCookies.External);
        return new(null, subject, proof.Code, proof.Recovery);
    }

    private async Task<IActionResult> EndSessionsAsync(AccountResult result)
    {
        if (result.Status != AccountStatus.Completed) return Result(result);
        live.Revoke(cookies.Id);
        player.Unlink(HttpContext);
        await HttpContext.SignOutAsync(AccountCookies.External);
        await HttpContext.SignOutAsync(AccountCookies.Scheme);
        return NoContent();
    }
}
