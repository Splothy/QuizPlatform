using Infrastructure.Persistence;

namespace Infrastructure.Administration;

public sealed class TechnicalCounters(TimeProvider clock)
{
    private readonly Lock gate = new();
    private readonly Dictionary<DateOnly, TechnicalStatistic> days = [];
    private readonly HashSet<DateOnly> dirty = [];
    internal const int RetentionDays = 30;

    private TechnicalStatistic Current(DateTime now)
    {
        var day = DateOnly.FromDateTime(now);
        if (!days.TryGetValue(day, out var row))
        {
            foreach (var old in days.Keys.Where(d => d <= day.AddDays(-RetentionDays) || !dirty.Contains(d)).ToArray())
            {
                days.Remove(old);
                dirty.Remove(old);
            }
            days[day] = row = new() { Day = day, Id = Guid.NewGuid() };
        }
        return row;
    }

    public void Request(int status, double milliseconds)
    {
        lock (gate)
        {
            var row = Current(clock.GetUtcNow().UtcDateTime);
            row.Requests++;
            if (status >= 500) row.ServerErrors++;
            else if (status >= 400) row.ClientErrors++;
            row.TotalMilliseconds += milliseconds;
            row.MaxMilliseconds = Math.Max(row.MaxMilliseconds, milliseconds);
            dirty.Add(row.Day);
        }
    }

    public void EmailSent()
    {
        lock (gate)
        {
            var row = Current(clock.GetUtcNow().UtcDateTime);
            row.Emails++;
            dirty.Add(row.Day);
        }
    }

    public void Cleanup(CleanupResult? result, TimeSpan duration)
    {
        if (result?.Mode == CleanupMode.AlreadyRunning) return;
        lock (gate)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var row = Current(now);
            row.CleanupAt = now;
            row.CleanupMode = result?.Mode.ToString() ?? "Failed";
            row.Processed = result?.Processed ?? 0;
            row.Deferred = result?.Deferred ?? true;
            row.CleanupMilliseconds = (long)duration.TotalMilliseconds;
            dirty.Add(row.Day);
        }
    }

    public TechnicalStatistic Today()
    {
        lock (gate) return Current(clock.GetUtcNow().UtcDateTime) with { };
    }

    internal TechnicalStatistic[] Pending()
    {
        lock (gate) return dirty.Select(day => days[day] with { }).ToArray();
    }

    internal void Acknowledge(TechnicalStatistic[] written)
    {
        lock (gate)
        {
            // Requests arriving while PostgreSQL was writing must stay dirty for the next batch.
            foreach (var row in written)
                if (days.GetValueOrDefault(row.Day) == row) dirty.Remove(row.Day);
        }
    }
}
