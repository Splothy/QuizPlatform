using System.Globalization;

namespace Infrastructure.Administration;

// Docker may expose either cgroup hierarchy. Missing counters stay unknown.
internal sealed record ContainerSample(long? Memory, long? Peak, long? Limit, double? Cores,
    long? Periods, long? Throttled)
{
    internal static ContainerSample Read(Func<string, string?> read)
    {
        static long? Parse(string? text) => long.TryParse(text, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : null;

        var v2 = read("memory.current");
        var memory = Parse(v2 ?? read("memory/memory.usage_in_bytes"));
        var peak = Parse(read(v2 != null ? "memory.peak" : "memory/memory.max_usage_in_bytes"));
        var limit = Parse(read(v2 != null ? "memory.max" : "memory/memory.limit_in_bytes"));
        // v1 uses a page-aligned LONG_MAX as its unlimited sentinel.
        if (limit is 0 or >= (1L << 60)) limit = null;

        var max = read("cpu.max")?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var quota = Parse(max == null ? read("cpu/cpu.cfs_quota_us") : max.ElementAtOrDefault(0));
        var period = Parse(max == null ? read("cpu/cpu.cfs_period_us") : max.ElementAtOrDefault(1));
        double? cores = quota > 0 && period > 0 ? (double)quota.Value / period.Value : null;
        var stat = read("cpu.stat") ?? read("cpu/cpu.stat");
        long? periods = null, throttled = null;
        foreach (var line in stat?.Split('\n') ?? [])
        {
            if (line.StartsWith("nr_periods ", StringComparison.Ordinal)) periods = Parse(line["nr_periods ".Length..]);
            if (line.StartsWith("nr_throttled ", StringComparison.Ordinal)) throttled = Parse(line["nr_throttled ".Length..]);
        }
        return new(memory, peak, limit, cores, periods, throttled);
    }

    internal double? ThrottlingSince(ContainerSample previous)
    {
        var elapsed = Periods - previous.Periods;
        var restricted = Throttled - previous.Throttled;
        return elapsed > 0 && restricted >= 0 && restricted <= elapsed
            ? Math.Round(100d * restricted.Value / elapsed.Value, 2) : null;
    }
}
