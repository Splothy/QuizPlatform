namespace Application.Administration;

public interface ITechnicalMonitoring
{
    Task<MonitoringReport> ReportAsync(int signalRConnections, CancellationToken token);
}

public sealed record MonitoringReport(DateTime GeneratedAt, RuntimeMetrics Runtime, HttpMetrics Api,
    DatabaseMetrics Database, int SignalRConnections, ResourceUsage LiveGames, StorageMetrics Storage, ResourceUsage EmailsToday,
    CleanupMetrics? LastCleanup);

public sealed record RuntimeMetrics(string DotNet, long UptimeSeconds, ResourceUsage WorkingSetBytes,
    long ManagedHeapBytes, ResourceUsage? CpuPercent, long PeakWorkingSetBytes, ResourceUsage? ContainerMemoryBytes,
    long? ContainerPeakBytes, double? ThrottledPeriodsPercent, int OpenLiveTransports,
    int ImagesProcessing, int ImagesWaiting, ResourceUsage LiveCacheBytes, int CachedRooms);
public sealed record HttpMetrics(DateOnly Day, long Requests, long ClientErrors, long ServerErrors,
    double AverageMilliseconds, double MaxMilliseconds);
public sealed record DatabaseMetrics(ResourceUsage Bytes, long Connections, long ActiveConnections,
    ResourceUsage ServerConnections);
public sealed record StorageMetrics(string Provider, int Month, ResourceUsage Bytes, ResourceUsage Reads,
    ResourceUsage Writes);
public sealed record CleanupMetrics(DateTime At, string Mode, int Processed, bool Deferred, long Milliseconds);

public sealed record ResourceUsage(double Value, double? Limit)
{
    public string? Status => Limit is not > 0 ? null :
        Value >= Limit * 0.9 ? "critical" : Value >= Limit * 0.8 ? "warning" : "normal";
}
