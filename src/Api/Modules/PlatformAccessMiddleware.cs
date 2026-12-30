using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules;

[AttributeUsage(AttributeTargets.Class)]
internal sealed class ExistingLiveGameAttribute : Attribute;

internal sealed class PlatformAccessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AccountCookies account, ApplicationDbContext db)
    {
        // Existing seats must be able to finish and reconnect. Joining and creating runs stay gated.
        if (context.GetEndpoint()?.Metadata.GetMetadata<ExistingLiveGameAttribute>() != null ||
            context.Items.ContainsKey(typeof(Application.Quizzes.Live.LiveIdentity)))
        {
            await next(context);
            return;
        }
        var path = context.Request.Path;
        var registration = path.StartsWithSegments("/api/auth/register") ||
            path.StartsWithSegments("/api/auth/verify-email") ||
            path.StartsWithSegments("/api/auth/google/start/register");
        var publicRead = account.Current == null &&
            (path.StartsWithSegments("/api/quizzes") || path.StartsWithSegments("/api/categories") ||
             path.StartsWithSegments("/api/runs") || path.StartsWithSegments("/api/attempts"));
        if (registration || publicRead)
        {
            var settings = await db.PlatformSettings.AsNoTracking()
                .Select(s => new { s.RegistrationEnabled, s.Maintenance }).SingleAsync(context.RequestAborted);
            if (settings.Maintenance || registration && !settings.RegistrationEnabled)
            {
                await Results.Problem(statusCode: settings.Maintenance ? 503 : 403,
                    title: settings.Maintenance ? "Maintenance in progress." : "Registration disabled.").ExecuteAsync(context);
                return;
            }
        }

        // Session validation already fetched the maintenance flag with the account and role.
        if (!path.StartsWithSegments("/api/auth") && !account.IsAdministrator &&
            account.Current is { Maintenance: true })
        {
            await Results.Problem(statusCode: 503, title: "Maintenance in progress.").ExecuteAsync(context);
            return;
        }
        await next(context);
    }
}
