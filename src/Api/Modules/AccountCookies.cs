using Application.Accounts;
using System.Security.Claims;
using Application.Common.Interfaces.Services;
using Domain.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Api.Modules;

public sealed class AccountCookies(ISessionStore sessions) : CookieAuthenticationEvents, ICurrentAccount
{
    public const string Scheme = "QuizSession";
    public const string External = "GoogleResult";
    public const string Full = "FullSession";
    public const string AnySession = "AnySession";

    public SessionInfo Current { get; private set; } = null!;
    public static string Next(SessionInfo info) => !info.Session.Pending ? "authenticated"
        : info.Account.TwoFactorEnabled ? "2fa" : "setup";

    public Guid Id => Current.Account.Id;
    public bool IsSuperAdmin => Current is { Session.Pending: false, Role: AccountRoles.SuperAdmin };
    public bool IsAdministrator => Current is { Session.Pending: false, Role: AccountRoles.SuperAdmin or AccountRoles.Admin };

    private static ClaimsPrincipal Principal(SessionInfo info)
    {
        var identity = new ClaimsIdentity(Scheme);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, info.Account.Id.ToString()));
        identity.AddClaim(new Claim("sid", info.Session.Id.ToString()));
        if (!info.Session.Pending)
        {
            identity.AddClaim(new Claim(Full, "true"));
            identity.AddClaim(new Claim(ClaimTypes.Role, info.Role));
        }
        return new ClaimsPrincipal(identity);
    }

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        if (Guid.TryParse(context.Principal?.FindFirstValue("sid"), out var id)
            && await sessions.GetAsync(id, context.HttpContext.RequestAborted) is { } info)
        {
            Current = info;
            context.ReplacePrincipal(Principal(info));
            return;
        }
        context.RejectPrincipal();
    }

    public async Task SignInAsync(HttpContext http, SessionInfo info)
    {
        if (Current != null && Current.Session.Id != info.Session.Id)
            await sessions.ConsumeAsync(Current.Session.Id, http.RequestAborted);
        await http.SignInAsync(Scheme, Principal(info), new AuthenticationProperties
        {
            ExpiresUtc = info.Session.ExpiresAt, IsPersistent = !info.Session.Pending, AllowRefresh = false
        });
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
