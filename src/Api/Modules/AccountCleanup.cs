using System.Security.Cryptography;
using System.Text;
using Infrastructure.Administration;

namespace Api.Modules;

internal sealed class AccountCleanup(IServiceScopeFactory scopes, IConfiguration config, TimeProvider clock,
    TechnicalCounters counters, ILogger<AccountCleanup> logger)
    : BackgroundService
{
    private readonly SemaphoreSlim requested = new(0, 1);
    private int busy;

    public static IResult Trigger(HttpContext context, AccountCleanup worker)
    {
        var secret = worker.Secret;
        if (secret == null) return Results.NotFound();
        var supplied = context.Request.Headers["X-Cleanup-Secret"].ToString();
        if (!context.Request.IsHttps || supplied.Length > 512 ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(supplied)))
            return Results.Unauthorized();

        if (Interlocked.CompareExchange(ref worker.busy, 1, 0) != 0) return Results.Conflict();
        worker.requested.Release();
        return Results.Accepted();
    }

    private string? Secret => config["Cleanup:Secret"] is { Length: >= 32 and <= 512 } value &&
        !string.IsNullOrWhiteSpace(value) ? value : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Allow the hourly trigger to wake a sleeping host. Keep a fallback if the cron misses a run.
        var normal = TimeSpan.FromHours(1);
        var delay = Secret == null ? TimeSpan.Zero : normal;
        long? liveSince = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!await requested.WaitAsync(delay, stoppingToken) && Interlocked.CompareExchange(ref busy, 1, 0) != 0)
                continue;

            delay = normal;
            var started = clock.GetTimestamp();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var catchUp = liveSince.HasValue && clock.GetElapsedTime(liveSince.Value) >= TimeSpan.FromMinutes(15);
                var result = await scope.ServiceProvider.GetRequiredService<AdaptiveCleanup>().RunAsync(stoppingToken, catchUp);
                counters.Cleanup(result, clock.GetElapsedTime(started));
                if (result.Mode == CleanupMode.Live) liveSince ??= clock.GetTimestamp();
                else if (result.Mode != CleanupMode.AlreadyRunning) liveSince = null;
                logger.LogInformation("Cleanup {Mode}: {Batches} batches, {Count} processed, deferred {Deferred}.",
                    result.Mode, result.Batches, result.Processed, result.Deferred);
                if (result.Deferred) delay = TimeSpan.FromMinutes(2);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                counters.Cleanup(null, clock.GetElapsedTime(started));
                logger.LogWarning(error, "Cleanup failed. Retrying in five minutes.");
                delay = TimeSpan.FromMinutes(5);
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        }
    }
}
