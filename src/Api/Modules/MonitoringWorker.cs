using Infrastructure.Administration;

namespace Api.Modules;

internal sealed class MonitoringWorker(RuntimeSampler runtime, MonitoringStore store, TimeProvider clock,
    ILogger<MonitoringWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10), clock);
        var last = clock.GetTimestamp();
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                runtime.Sample();
                if (clock.GetElapsedTime(last) < TimeSpan.FromMinutes(5)) continue;
                last = clock.GetTimestamp();
                await FlushAsync(stoppingToken);
            }
        }
        finally { await FlushAsync(CancellationToken.None); }
    }

    private async Task FlushAsync(CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        try { await store.FlushAsync(limit.Token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            logger.LogWarning("Monitoring batch not saved ({ErrorType}).", error.GetType().Name);
        }
    }
}
