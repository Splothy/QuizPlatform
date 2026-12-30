using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Application.Administration;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Api.Tests.Integration;

public sealed partial class LiveLoadTests
{
    private static object Summary(IEnumerable<double> times)
    {
        var sorted = times.Order().ToArray();
        return new { count = sorted.Length, p95 = sorted[(int)Math.Ceiling(sorted.Length * .95) - 1], max = sorted[^1] };
    }

    private sealed record DatabaseSample(long Bytes, long Indexes, long DbBytes, long TempBytes, long TempFiles,
        long Deadlocks, long SeatPages, long ReusedSeats, long DueAttempts, long DueRooms, long DueCodes,
        long Pending, long Batches, long DeadRows, long Vacuums, long Participants);

    private Task<DatabaseSample> DatabaseState(long previousPages = 0)
        => DbContext.Database.SqlQuery<DatabaseSample>($"""
            SELECT sum(pg_total_relation_size(relid))::bigint AS bytes, sum(pg_indexes_size(relid))::bigint AS indexes,
                pg_database_size(current_database()) AS db_bytes,
                (SELECT temp_bytes FROM pg_stat_database WHERE datname = current_database()) AS temp_bytes,
                (SELECT temp_files FROM pg_stat_database WHERE datname = current_database()) AS temp_files,
                (SELECT deadlocks FROM pg_stat_database WHERE datname = current_database()) AS deadlocks,
                pg_relation_size('live_seats') / current_setting('block_size')::int AS seat_pages,
                (SELECT count(*) FROM live_seats WHERE (ctid::text::point)[0] < {previousPages}) AS reused_seats,
                (SELECT count(*) FROM attempts WHERE expires_at <= now()) AS due_attempts,
                (SELECT count(*) FROM live_rooms l JOIN play_runs r ON l.id=r.id WHERE r.details_until <= now()) AS due_rooms,
                (SELECT count(*) FROM email_challenges WHERE expires_at <= now()) AS due_codes,
                (SELECT count(*) FROM attempts WHERE NOT summarized AND finished_at IS NOT NULL) AS pending,
                (SELECT count(*) FROM live_answer_batches) AS batches,
                sum(n_dead_tup)::bigint AS dead_rows, sum(autovacuum_count)::bigint AS vacuums,
                (SELECT count(*) FROM participants) AS participants
            FROM pg_stat_user_tables WHERE schemaname = 'public'
            """).SingleAsync();

    private async Task<(Guid Quiz, Guid Version, string Search)> PrepareSoak(HttpClient owner)
    {
        var doc = await Document();
        using var catalogOwner = await Member();
        var template = await Create(catalogOwner, doc);
        var version = await Publish(catalogOwner, template, "private");
        await CatalogLoadTests.SeedCatalog(DbContext, template.Id, version.VersionId);
        using var visitor = Guest();
        await RefreshCsrfAsync(visitor);
        var report = await Document(10);
        var quiz = await Create(owner, report);
        var publication = await Publish(owner, quiz);
        var start = await PlayApiTest.Start(visitor, quiz.Id);
        var path = $"/api/attempts/{start.GetProperty("attemptId").GetGuid()}/answers";
        foreach (var question in report.Questions!) await Post(visitor, path, PlayApiTest.Pick(question));
        await CatalogLoadTests.SeedReports(DbContext, quiz.Id, 10_000);
        // Model a historical, already processed report and a populated catalogue leaderboard.
        await DbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE participants SET guest = false WHERE scope = {quiz.Id};
            UPDATE attempts SET summarized = true WHERE scope = {quiz.Id};
            ANALYZE attempts;
            ANALYZE participants;
            """);
        var ids = doc.CategoryIds!;
        return (quiz.Id, publication.VersionId,
            $"{Root}?search=catalogfixture%2012&categoryId={ids[0]}&categoryId={ids[1]}&maxMinutes=1&page=2");
    }

    private async Task SoakAsync()
    {
        var minutes = int.Parse(Environment.GetEnvironmentVariable("QUIZ_SOAK_MINUTES") ?? "120");
        Assert.InRange(minutes, 1, 240);
        var path = Path.Combine(AppContext.BaseDirectory, $"soak-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl");
        await using var log = new StreamWriter(path) { AutoFlush = true };
        output.WriteLine($"SOAK {path}");
        void Record(object value) => log.WriteLine(JsonSerializer.Serialize(value, JsonSerializerOptions.Web));

        using var owner = await Member();
        using var visitor = Guest();
        var fixture = await PrepareSoak(owner);
        var probes = new (string Name, HttpClient Client, string Path, Func<JsonElement, int> Count, int Expected)[]
        {
            ("catalog", visitor, Root, page => page.GetProperty("total").GetInt32(), 10001),
            ("search", visitor, fixture.Search, page => page.GetProperty("total").GetInt32(), 111),
            ("board", owner, $"{Root}/{fixture.Quiz}/leaderboard", page => page.GetProperty("total").GetInt32(), 10000),
            ("report", owner, $"{Root}/{fixture.Quiz}/statistics?page=2",
                page => page.GetProperty("participants").GetProperty("total").GetInt32(), 10000),
            ("distribution", owner, $"/api/runs/{fixture.Version}/statistics",
                page => page.GetProperty("questions").EnumerateArray().Sum(q => q.GetProperty("correct").GetInt32()), 100000)
        };
        async Task<double> ReadPage(int index)
        {
            var probe = probes[index];
            var start = Stopwatch.GetTimestamp();
            using var response = await probe.Client.GetAsync(probe.Path);
            var page = await Read<JsonElement>(response);
            Assert.Equal(probe.Expected, probe.Count(page));
            return Ms(start);
        }

        async Task QueryWaves(int cycle, CancellationToken stop)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(4));
            var wave = 0;
            do
            {
                var tasks = Enumerable.Range(0, probes.Length).Select(ReadPage).ToArray();
                var sample = wave++ % 5 == 0;
                var memory = sample ? await Factory.PostgresMemoryAsync() : null;
                var state = sample ? await Report() : null;
                var durations = await Task.WhenAll(tasks);
                Record(new
                {
                    cycle, wave, at = DateTimeOffset.UtcNow,
                    ms = probes.Select((p, i) => (p.Name, durations[i])).ToDictionary(x => x.Name, x => x.Item2),
                    memory, connections = state?.Database.Connections, active = state?.Database.ActiveConnections,
                    sockets = state?.SignalRConnections, cache = state?.Runtime.LiveCacheBytes.Value,
                    rss = state?.Runtime.WorkingSetBytes.Value
                });
            } while (await timer.WaitForNextTickAsync(stop));
        }

        var api = server!;
        var initial = await DatabaseState();
        var cpu = api.CpuTime;
        var clock = Stopwatch.StartNew();
        var previous = initial;
        int[] sizes = [30, 60, 100, 250];
        var cycle = 0;
        Record(new { started = DateTimeOffset.UtcNow, minutes, initial, memory = await Factory.PostgresMemoryAsync() });
        while (clock.Elapsed < TimeSpan.FromMinutes(minutes))
        {
            var players = sizes[cycle++ % sizes.Length];
            var from = clock.Elapsed;
            beforeGame = await Report();
            // Give the two in-game passes more than 16 expired rows so the idle pass has work too.
            await DbContext.Database.ExecuteSqlRawAsync("""
                INSERT INTO email_challenges(id, email, normalized_email, purpose, protected_code, created_at, expires_at, failures)
                SELECT gen_random_uuid(), 'test', gen_random_uuid()::text, 'register', 'test',
                    now() - interval '20 minutes', now() - interval '1 minute', 0 FROM generate_series(1, 24)
                """);
            using var stop = new CancellationTokenSource();
            var reads = QueryWaves(cycle, stop.Token);
            object? game = null;
            DatabaseSample queued;
            MonitoringReport finished;
            MonitoringReport idle;
            try
            {
                await PlaySeries(players, stats => game = stats);
                finished = await Report();
                // Accelerate retention only for finished live games in this disposable database.
                await DbContext.Database.ExecuteSqlRawAsync("""
                    UPDATE play_runs r SET details_until = now() - interval '1 minute'
                    FROM live_rooms l WHERE r.id = l.id AND l.ended_at IS NOT NULL;
                    UPDATE attempts a SET expires_at = now() - interval '1 minute'
                    FROM live_rooms l WHERE a.run_id = l.id AND l.ended_at IS NOT NULL;
                    """);
                queued = await DatabaseState(previous.SeatPages);
                // VerifyFinish already waited five seconds. Let the 30-second editor window close.
                await Task.Delay(TimeSpan.FromSeconds(27));
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/internal/cleanup");
                request.Headers.Add("X-Cleanup-Secret", Factory.CleanupSecret);
                using var response = await monitor.SendAsync(request);
                Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(95));
                do
                {
                    await Task.Delay(250, timeout.Token);
                    idle = await Report();
                } while (idle.LastCleanup?.At == finished.LastCleanup?.At);
                var remaining = TimeSpan.FromMinutes(1) - (clock.Elapsed - from);
                if (remaining > TimeSpan.Zero) await Task.Delay(remaining);
            }
            finally
            {
                await stop.CancelAsync();
                try { await reads; }
                catch (OperationCanceledException) when (reads.IsCanceled && stop.IsCancellationRequested) { }
            }
            var after = await DatabaseState();
            idle = await Report();
            Record(new
            {
                cycle, players, at = DateTimeOffset.UtcNow, seconds = clock.Elapsed.TotalSeconds,
                duration = (clock.Elapsed - from).TotalSeconds, cpuSeconds = (api.CpuTime - cpu).TotalSeconds,
                game, queued, after, liveCleanup = finished.LastCleanup, cleanup = idle.LastCleanup,
                rss = idle.Runtime.WorkingSetBytes.Value, heap = idle.Runtime.ManagedHeapBytes,
                peak = api.PeakBytes, pgPeak = await Factory.PostgresPeakBytesAsync(),
                connections = idle.Database.Connections, idle.SignalRConnections, idle.Runtime.OpenLiveTransports,
                idle.Runtime.CachedRooms, cache = idle.Runtime.LiveCacheBytes.Value, idle.Api
            });
            Assert.Equal("Idle", idle.LastCleanup?.Mode);
            Assert.Equal(players, queued.DueAttempts);
            Assert.Equal(0, after.DueAttempts + after.DueRooms + after.DueCodes + after.Pending + after.Batches);
            Assert.Equal(initial.Deadlocks, after.Deadlocks);
            Assert.Equal(previous.Participants + players, after.Participants);
            Assert.Equal(0, idle.SignalRConnections + idle.Runtime.OpenLiveTransports + idle.Runtime.CachedRooms);
            Assert.Equal(0, idle.Api.ClientErrors + idle.Api.ServerErrors);
            previous = after;
        }
        Record(new { completed = DateTimeOffset.UtcNow, cycles = cycle, seconds = clock.Elapsed.TotalSeconds });
    }
}
