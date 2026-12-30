using Infrastructure.Play;

namespace Api.Modules;

internal sealed class AttemptDeadlines(IServiceScopeFactory scopes, DeadlineSignal signal, ILogger<AttemptDeadlines> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(15);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                delay = await scope.ServiceProvider.GetRequiredService<PlayMaintenance>().SettleDueAsync(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(e, "Attempt deadline check failed. Retrying on next tick.");
            }
            await signal.WaitAsync(delay, stoppingToken);
        }
    }
}
