using System.Diagnostics;
using System.Globalization;
using Infrastructure.Editor;
using Infrastructure.Live;
using Application.Administration;
using Microsoft.Extensions.Configuration;

namespace Infrastructure.Administration;

public sealed class RuntimeSampler(IConfiguration configuration, TimeProvider clock,
    ImageProcessingQueue images, LiveContentCache cache)
{
    private readonly long started = clock.GetTimestamp();
    private long previous = clock.GetTimestamp();
    private TimeSpan previousCpu = Environment.CpuUsage.TotalTime;
    private sealed record Snapshot(ContainerSample Container, ResourceUsage? Cpu, double? Throttled);
    private readonly double? cores = Limit(configuration, "CpuCores");
    private readonly double? memory = Limit(configuration, "MemoryLimitBytes");
    private volatile Snapshot sample = new(ContainerSample.Read(Cgroup), null, null);
    private int transports;

    internal static double? Limit(IConfiguration config, string name) => Number(config["Monitoring:" + name]);

    private static double? Number(string? text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
            double.IsFinite(value) && value > 0 ? value : null;

    private static string? Cgroup(string name)
    {
        if (!OperatingSystem.IsLinux()) return null;
        try { return File.ReadAllText("/sys/fs/cgroup/" + name).Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void TransportOpened() => Interlocked.Increment(ref transports);
    public void TransportClosed() => Interlocked.Decrement(ref transports);

    public void Sample()
    {
        var current = ContainerSample.Read(Cgroup);
        var now = clock.GetTimestamp();
        var time = Environment.CpuUsage.TotalTime;
        var elapsed = clock.GetElapsedTime(previous, now);
        if (elapsed <= TimeSpan.Zero) return;
        var capacity = cores ?? current.Cores ?? Environment.ProcessorCount;
        var percent = Math.Round(100 * (time - previousCpu).TotalSeconds / elapsed.TotalSeconds / capacity, 2);
        sample = new(current, new(percent, 100), current.ThrottlingSince(sample.Container));
        previous = now;
        previousCpu = time;
    }

    public RuntimeMetrics Read()
    {
        var snapshot = sample;
        var container = snapshot.Container;
        var limit = memory ?? container.Limit;
        using var process = Process.GetCurrentProcess();
        var current = Environment.WorkingSet;
        return new(Environment.Version.ToString(), (long)clock.GetElapsedTime(started).TotalSeconds,
            new(current, limit), GC.GetTotalMemory(false), snapshot.Cpu, Math.Max(current, process.PeakWorkingSet64),
            container.Memory is long bytes ? new(bytes, limit) : null, container.Peak, snapshot.Throttled,
            Volatile.Read(ref transports), images.Processing, images.Waiting, cache.Usage, cache.Count);
    }
}
