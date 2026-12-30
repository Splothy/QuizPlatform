using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Infrastructure.Administration;

public sealed class MonitoringStore(TechnicalCounters counters, IServiceScopeFactory scopes, TimeProvider clock)
{
    private DateOnly? pruned;

    // Only the background worker writes. Retrying a batch replaces the same cumulative totals.
    public async Task FlushAsync(CancellationToken token)
    {
        var rows = counters.Pending();
        if (rows.Length == 0) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var day = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (pruned != day)
        {
            var cutoff = day.AddDays(-TechnicalCounters.RetentionDays);
            await db.TechnicalStatistics.Where(s => s.Day <= cutoff).ExecuteDeleteAsync(token);
            pruned = day;
        }
        var ids = rows.Select(s => s.Id).ToArray();
        var existing = await db.TechnicalStatistics.Where(s => ids.Contains(s.Id)).Select(s => s.Id).ToListAsync(token);
        foreach (var row in rows)
            db.Entry(row).State = existing.Contains(row.Id) ? EntityState.Modified : EntityState.Added;
        await db.SaveChangesAsync(token);
        counters.Acknowledge(rows);
    }
}
