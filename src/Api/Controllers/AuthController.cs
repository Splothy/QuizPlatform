using Api.Dtos.Accounts;
using Api.Modules;
using Application.Accounts;
using Application.Accounts.Commands;
using Domain.Accounts;
using MediatR;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Controllers;

[ApiController]
[Route("api/auth")]
[EnableRateLimiting("auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed partial class AuthController(
    ISender sender,
    AccountCookies cookies, ISessionStore sessions, LiveBus live, PlayerIdentity player) : ControllerBase
{
    [AllowAnonymous, DisableRateLimiting, HttpGet("csrf")]
    public IActionResult Csrf([FromServices] IAntiforgery antiforgery)
        => Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });

    [AllowAnonymous, HttpPost("register")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Register(RegisterAccountCommand request, CancellationToken token)
        => Result(await sender.Send(request, token));

    [AllowAnonymous, HttpPost("verify-email")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> VerifyEmail(VerifyEmailCommand request, CancellationToken token)
        => Result(await sender.Send(request, token));

    [AllowAnonymous, HttpPost("forgot-password")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Forgot(ForgotPasswordDto request, CancellationToken token)
        => Result(await sender.Send(new ForgotPassword(request.Email), token));

    [AllowAnonymous, HttpPost("reset-password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Reset(ResetPasswordDto request, CancellationToken token)
        => Result(await sender.Send(new ResetPassword(request.RequestId, request.Code, request.Password), token));

    [AllowAnonymous, HttpPost("login")]
    public async Task<IActionResult> Login(LoginDto request, CancellationToken token)
    {
        var info = await sessions.LoginAsync(request.Email, request.Password, token);
        if (info == null) return Unauthorized();
        await cookies.SignInAsync(HttpContext, info);
        return Ok(new { next = AccountCookies.Next(info) });
    }

    [Authorize(Policy = AccountCookies.AnySession), HttpPost("2fa/setup")]
    public async Task<IActionResult> Setup()
    {
        var key = await sessions.SetupAsync(cookies.Current);
        if (key == null) return Conflict();
        var label = Uri.EscapeDataString(cookies.Current.Account.Email!);
        return Ok(new { key, uri = $"otpauth://totp/Quiboo:{label}?secret={key}&issuer=Quiboo" });
    }

    [Authorize(Policy = AccountCookies.AnySession), HttpPost("2fa/enable")]
    public async Task<IActionResult> Enable(FactorDto request, CancellationToken token)
    {
        var result = await sessions.EnableAsync(cookies.Current, request.Code, token);
        if (result == null) return Unauthorized();
        await cookies.SignInAsync(HttpContext, result.Value.Session);
        return Ok(new { recoveryCodes = result.Value.Codes });
    }

    [Authorize(Policy = AccountCookies.AnySession), HttpPost("2fa")]
    public async Task<IActionResult> VerifyFactor(FactorDto request, CancellationToken token)
    {
        var info = await sessions.CompleteAsync(cookies.Current, request.Code, request.Recovery, token);
        if (info == null) return Unauthorized();
        await cookies.SignInAsync(HttpContext, info);
        return Ok(new { next = "authenticated" });
    }

    [Authorize(Roles = AccountRoles.User), HttpPost("2fa/disable")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Disable(FactorDto request, CancellationToken token)
    {
        if (!await sessions.DisableAsync(cookies.Current, request.Code, request.Recovery, token))
            return Unauthorized();
        live.Revoke(cookies.Id);
        player.Unlink(HttpContext);
        await HttpContext.SignOutAsync(AccountCookies.Scheme);
        return NoContent();
    }

    [AllowAnonymous, HttpGet("session")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Session(
        [FromServices] IAuthorizationService authorization,
        [FromServices] IAuthorizationPolicyProvider policies, CancellationToken token)
    {
        if (User.Identity?.IsAuthenticated != true) return NoContent();
        var policy = await policies.GetDefaultPolicyAsync();
        var access = await authorization.AuthorizeAsync(User, HttpContext, policy);
        return access.Succeeded ? await Profile(token) : NoContent();
    }

    [Authorize, HttpGet("me")]
    public Task<IActionResult> Me(CancellationToken token) => Profile(token);

    private async Task<IActionResult> Profile(CancellationToken token)
    {
        var user = cookies.Current.Account;
        var methods = await sessions.MethodsAsync(user.Id, token);
        return Ok(new
        {
            user.Id, user.Email, user.FirstName, user.LastName, user.Nickname, user.Avatar,
            profileType = user.ProfileType.ToString(), cookies.Current.Role, user.TwoFactorEnabled,
            methods.HasPassword, methods.GoogleLinked
        });
    }

    [Authorize(Policy = AccountCookies.AnySession), HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken token)
    {
        await sessions.ConsumeAsync(cookies.Current.Session.Id, token);
        live.Revoke(cookies.Id, cookies.Current.Session.Id);
        player.Unlink(HttpContext);
        await HttpContext.SignOutAsync(AccountCookies.Scheme);
        return NoContent();
    }

    [Authorize, HttpPost("logout-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> LogoutAll(CancellationToken token)
    {
        await sessions.RevokeAllAsync(cookies.Id, token);
        live.Revoke(cookies.Id);
        player.Unlink(HttpContext);
        await HttpContext.SignOutAsync(AccountCookies.Scheme);
        return NoContent();
    }

    private IActionResult Result(AccountResult result) => result.Status switch
    {
        AccountStatus.Sent => Accepted(new { result.RequestId }),
        AccountStatus.Completed => NoContent(),
        AccountStatus.Conflict when result.Continuation != null =>
            Conflict(new { error = "nickname_taken", result.RequestId, result.Continuation }),
        AccountStatus.Conflict => Problem(statusCode: 409, title: "Account data is already in use or changed."),
        AccountStatus.Unauthorized => Unauthorized(),
        AccountStatus.Forbidden => Forbid(),
        AccountStatus.RetryLater => Problem(statusCode: 429, title: "Please wait before requesting a new code."),
        AccountStatus.MailUnavailable => Problem(statusCode: 503, title: "Email delivery is unavailable."),
        _ => Problem(statusCode: 400, title: "Invalid or expired request.")
    };
}
