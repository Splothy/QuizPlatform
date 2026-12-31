using Application.Administration;
using Application.Quizzes.Editor;
using Infrastructure.Editor;
using Infrastructure.Persistence;
using Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Infrastructure.Administration;

public sealed class TechnicalMonitoring(ApplicationDbContext db, TechnicalCounters counters, RuntimeSampler runtime,
    IMediaLibrary media, AnalyticsCache cache, IConfiguration config, TimeProvider clock,
    MediaStorageSettings mediaSettings) : ITechnicalMonitoring
{
    private sealed record Connections(long Local, long Active, long Total, int Maximum, long Games, int GameLimit);
    private sealed record Size(long Bytes);

    public async Task<MonitoringReport> ReportAsync(int signalRConnections, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var current = counters.Today();
        // Include previous processes, replacing this process's saved totals with its latest counters.
        var other = await db.TechnicalStatistics.AsNoTracking()
            .Where(s => s.Day == current.Day && s.Id != current.Id).ToListAsync(token);
        other.Add(current);
        var requests = other.Sum(s => s.Requests);
        var api = new HttpMetrics(current.Day, requests, other.Sum(s => s.ClientErrors), other.Sum(s => s.ServerErrors),
            requests == 0 ? 0 : Math.Round(other.Sum(s => s.TotalMilliseconds) / requests, 2),
            Math.Round(other.Max(s => s.MaxMilliseconds), 2));

        var last = other.MaxBy(s => s.CleanupAt);
        if (last?.CleanupAt == null)
        {
            // A cleanup just before midnight may still be waiting for the next flush.
            var pending = counters.Pending().MaxBy(s => s.CleanupAt);
            var cutoff = current.Day.AddDays(-TechnicalCounters.RetentionDays);
            last = await db.TechnicalStatistics.AsNoTracking().Where(s => s.Day > cutoff && s.CleanupAt != null)
                .OrderByDescending(s => s.CleanupAt).FirstOrDefaultAsync(token);
            if (pending?.CleanupAt is { } finished && (last == null || finished > last.CleanupAt)) last = pending;
        }
        var cleanup = last?.CleanupAt is { } at
            ? new CleanupMetrics(at, last.CleanupMode!, last.Processed, last.Deferred, last.CleanupMilliseconds) : null;

        var connections = await db.Database.SqlQueryRaw<Connections>("""
            SELECT count(*) FILTER (WHERE datname = current_database()) AS local,
                count(*) FILTER (WHERE datname = current_database() AND state = 'active') AS active,
                count(*) AS total, current_setting('max_connections')::int AS maximum,
                (SELECT count(*) FROM live_rooms WHERE ended_at IS NULL) AS games,
                (SELECT concurrent_games FROM platform_settings) AS game_limit
            FROM pg_stat_activity WHERE backend_type = 'client backend'
            """).SingleAsync(token);
        var size = await cache.GetAsync("database-size", 15, () =>
            db.Database.SqlQueryRaw<Size>("SELECT pg_database_size(current_database()) AS bytes").SingleAsync(token), token);
        var database = new DatabaseMetrics(new(size.Bytes, RuntimeSampler.Limit(config, "DatabaseLimitBytes")),
            connections.Local, connections.Active, new(connections.Total, connections.Maximum));

        var usage = await media.UsageAsync(token);
        var storage = new StorageMetrics(mediaSettings.Provider, usage.Month,
            new(usage.Bytes, mediaSettings.CapacityBytes), new(usage.Reads, MediaLibrary.ReadBudget),
            new(usage.Writes, MediaLibrary.WriteBudget));
        return new(now, runtime.Read(), api, database, signalRConnections, new(connections.Games, connections.GameLimit),
            storage, new(other.Sum(s => s.Emails), RuntimeSampler.Limit(config, "DailyEmailLimit")), cleanup);
    }
}
