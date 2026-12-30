using System.Security.Cryptography;
using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Microsoft.AspNetCore.DataProtection;

namespace Api.Modules;

public sealed class PlayerIdentity(AccountCookies account, IDataProtectionProvider provider, TimeProvider clock)
{
    private const string Cookie = "__Host-quiz-play";
    private readonly IDataProtector protector = provider.CreateProtector("QuizPlatform.Play.Browser.v1");

    private void Save(HttpContext context, Guid device, Guid? user, DateTimeOffset? originalExpiry)
    {
        var now = clock.GetUtcNow();
        var expires = originalExpiry ?? now.AddDays(365);
        if (expires <= now) return;
        var value = protector.Protect($"{device}/{user}/{expires.ToUnixTimeSeconds()}");
        context.Response.Cookies.Append(Cookie, value, new CookieOptions
        {
            Path = "/", Secure = true, HttpOnly = true, IsEssential = true,
            SameSite = SameSiteMode.Lax, Expires = expires, MaxAge = expires - now
        });
    }

    public void Unlink(HttpContext context)
    {
        var (device, last, expires) = Read(context);
        if (last != null) Save(context, device, null, expires);
    }

    internal (Guid Device, Guid? Last, DateTimeOffset? Expires) Read(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(Cookie, out var value) || value.Length > 1024) return default;
        try
        {
            var parts = protector.Unprotect(value).Split('/');
            if (parts.Length is not (2 or 3) || !Guid.TryParse(parts[0], out var device)) return default;
            Guid? last = Guid.TryParse(parts[1], out var id) ? id : null;
            // Preserve existing attempts when upgrading the previous two-field cookie.
            if (parts.Length == 2) return (device, last, null);
            var now = clock.GetUtcNow();
            if (long.TryParse(parts[2], out var seconds) && seconds > now.ToUnixTimeSeconds() &&
                seconds <= now.AddDays(365).ToUnixTimeSeconds())
                return (device, last, DateTimeOffset.FromUnixTimeSeconds(seconds));
        }
        catch (CryptographicException) { /* Foreign or invalid cookie. */ }
        return default;
    }

    public Player Get(HttpContext context, bool initialize = false)
    {
        if (account.Current is { Session.Pending: true }) throw new EditorException(403, "Complete sign-in.");
        var (device, last, expires) = Read(context);
        var user = account.Current?.Account;
        if (initialize && (expires == null || user != null && last != user.Id))
        {
            if (device == Guid.Empty) device = Guid.NewGuid();
            // The exception handler clears response headers on an unknown invitation.
            // Keep the same browser budget on the next try, including after a 404.
            context.Response.OnStarting(() =>
            {
                Save(context, device, user?.Id ?? last, expires);
                return Task.CompletedTask;
            });
        }
        return user == null ? new Player(device, device, true, "Гість", "Гість", BlockedAccount: last)
            : new Player(user.Id, device, false, user.Nickname, $"{user.FirstName} {user.LastName}", account.IsAdministrator);
    }
}
