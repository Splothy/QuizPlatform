using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Modules;

internal static class DatabaseAvailability
{
    internal static async Task ReadyAsync(HttpContext context)
    {
        var db = context.RequestServices.GetRequiredService<ApplicationDbContext>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        var ready = false;
        try
        {
            ready = await db.PlatformSettings.AnyAsync(s => !s.Maintenance, timeout.Token);
        }
        catch (Exception error) when (!context.RequestAborted.IsCancellationRequested &&
            (error is NpgsqlException or TimeoutException or OperationCanceledException || TemporaryFailure(error)))
        {
            // Return only the status. Never expose connection details to the probe.
        }
        context.Response.StatusCode = ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
    }

    internal static bool TemporaryFailure(Exception? error)
    {
        while (error != null)
        {
            if (error is NpgsqlException { IsTransient: true }) return true;
            error = error.InnerException;
        }
        return false;
    }

    // Startup steps use fresh scopes and read committed state on each pass. Never replay HTTP writes.
    internal static async Task DuringStartupAsync(Func<CancellationToken, Task> initialize,
        ILogger logger, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await initialize(token);
                return;
            }
            catch (Exception e) when (attempt < 3 && !token.IsCancellationRequested && TemporaryFailure(e))
            {
                logger.LogWarning("Temporary database failure during startup attempt {Attempt}. Retrying.", attempt);
                await Task.Delay(TimeSpan.FromSeconds(3), token);
            }
        }
    }
}
