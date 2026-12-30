using Application.Accounts;
using System.Security.Claims;
using Api.Dtos.Accounts;
using Api.Modules;
using Domain.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Controllers;

[ApiController]
[Route("api/auth/google")]
[EnableRateLimiting("auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GoogleController(IGoogleAccounts accounts, AccountCookies cookies,
    IAuthenticationSchemeProvider schemes) : ControllerBase
{
    [AllowAnonymous, HttpPost("start/{mode}")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public async Task<IActionResult> Start(string mode, [FromQuery] bool web = false)
    {
        if (mode is not ("login" or "register" or "link" or "password" or "email-change" or "delete" or "restore"))
            return BadRequest();
        var requiresSession = mode is "link" or "password" or "email-change" or "delete";
        if (requiresSession && !User.HasClaim(AccountCookies.Full, "true")) return Unauthorized();
        if (await schemes.GetSchemeAsync(IGoogleAccounts.Provider) == null)
            return web ? LocalRedirect("/auth/google?error=unavailable")
                : Problem(statusCode: 503, title: "Google login is not configured.");

        await HttpContext.SignOutAsync(AccountCookies.External);
        var properties = new AuthenticationProperties
        {
            RedirectUri = web ? AccountModule.GoogleCallback : "/api/auth/google/result"
        };
        properties.Items["mode"] = mode;
        if (requiresSession) properties.Items["sid"] = cookies.Current.Session.Id.ToString();
        if (mode is "email-change" or "delete" or "restore") properties.SetParameter("prompt", "select_account");
        return Challenge(properties, IGoogleAccounts.Provider);
    }

    [AllowAnonymous, HttpGet("result")]
    public async Task<IActionResult> Result()
    {
        var ticket = await HttpContext.AuthenticateAsync(AccountCookies.External);
        if (!ticket.Succeeded) return Unauthorized();
        return Ok(new
        {
            mode = ticket.Properties!.Items["mode"],
            firstName = ticket.Principal!.FindFirstValue(ClaimTypes.GivenName),
            lastName = ticket.Principal.FindFirstValue(ClaimTypes.Surname)
        });
    }

    [Authorize, HttpPost("password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> AddPassword(PasswordDto request, CancellationToken token)
    {
        var ticket = await HttpContext.AuthenticateAsync(AccountCookies.External);
        if (!ticket.Succeeded || ticket.Properties!.Items["mode"] != "password" ||
            ticket.Properties.Items["sid"] != cookies.Current.Session.Id.ToString() ||
            ticket.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) is not { } subject ||
            !bool.TryParse(ticket.Principal.FindFirstValue("verified"), out var verified) || !verified ||
            await accounts.FindAsync(subject) != cookies.Id) return Unauthorized();

        if (!await accounts.AddPasswordAsync(cookies.Id, request.Password, token))
            return Conflict();
        await HttpContext.SignOutAsync(AccountCookies.External);
        await HttpContext.SignOutAsync(AccountCookies.Scheme);
        return NoContent();
    }

    [Authorize, HttpPost("unlink")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Unlink(PasswordDto request, CancellationToken token)
    {
        if (!await accounts.UnlinkAsync(cookies.Id, request.Password, token))
            return Unauthorized();
        await HttpContext.SignOutAsync(AccountCookies.External);
        await HttpContext.SignOutAsync(AccountCookies.Scheme);
        return NoContent();
    }

    [AllowAnonymous, HttpPost("complete")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Complete([FromBody] GoogleProfileDto? profile, CancellationToken token)
    {
        var ticket = await HttpContext.AuthenticateAsync(AccountCookies.External);
        if (!ticket.Succeeded || ticket.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) is not { } subject
            || ticket.Principal.FindFirstValue(ClaimTypes.Email) is not { } email
            || !bool.TryParse(ticket.Principal.FindFirstValue("verified"), out var verified) || !verified)
            return Unauthorized();

        var existing = await accounts.FindAsync(subject);
        Guid? user;
        switch (ticket.Properties!.Items["mode"])
        {
            case "link":
                if (!User.HasClaim(AccountCookies.Full, "true") ||
                    ticket.Properties.Items["sid"] != cookies.Current.Session.Id.ToString()) return Unauthorized();
                if (existing != null || !await accounts.LinkAsync(cookies.Id, subject, email))
                    return Conflict();
                await HttpContext.SignOutAsync(AccountCookies.External);
                return NoContent();
            case "register":
                if (existing != null) return Conflict();
                if (profile == null || !Enum.TryParse<ProfileType>(profile.ProfileType, true, out var type)
                    || !Enum.IsDefined(type)) return BadRequest();
                user = await accounts.CreateAsync(subject, email, profile.FirstName, profile.LastName,
                    profile.Nickname, type, token);
                if (user == null) return Conflict();
                break;
            case "login":
                user = existing;
                break;
            default:
                return BadRequest();
        }
        await HttpContext.SignOutAsync(AccountCookies.External);
        if (user == null) return Unauthorized();
        var info = await accounts.SignInAsync(user.Value, token);
        if (info == null) return Unauthorized();
        await cookies.SignInAsync(HttpContext, info);
        return Ok(new { next = AccountCookies.Next(info) });
    }
}
