using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using Application.Quizzes.Editor;
using Domain.Quizzes.Editor;
using Infrastructure.Administration;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using Xunit.Abstractions;

namespace Api.Tests.Integration;

public sealed partial class LiveLoadTests(IntegrationTestWebFactory factory, ITestOutputHelper output) : LiveApiTest(factory)
{
    internal sealed class Commands : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly ConcurrentBag<IDisposable> subscriptions = [];
        private long count;
        private readonly IHttpContextAccessor? http;
        private readonly HashSet<Guid>? runs;
        private long answerCount;
        private readonly ConcurrentBag<double> opens = [];
        public double[] OpenTimes => opens.Order().ToArray();
        public long AnswerCount => Interlocked.Read(ref answerCount);
        public long Count => Interlocked.Read(ref count);
        public Action<System.Data.Common.DbCommand>? Capture { get; init; }
        public Commands(IHttpContextAccessor? accessor = null, Guid[]? runIds = null)
        {
            http = accessor;
            runs = runIds?.ToHashSet();
            subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
        }
        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == "Microsoft.EntityFrameworkCore")
                subscriptions.Add(value.Subscribe(this, name => name == RelationalEventId.CommandExecuted.Name ||
                    http != null && name == RelationalEventId.ConnectionOpened.Name));
        }
        public void OnNext(KeyValuePair<string, object?> entry)
        {
            var request = http?.HttpContext?.Request;
            var answer = request?.Path.Value?.EndsWith("/answers", StringComparison.Ordinal) == true &&
                (runs == null || Guid.TryParse(request.RouteValues["id"]?.ToString(), out var id) && runs.Contains(id));
            if (entry.Value is ConnectionEndEventData connection)
            {
                if (answer) opens.Add(connection.Duration.TotalMilliseconds);
                return;
            }
            Interlocked.Increment(ref count);
            if (entry.Value is CommandExecutedEventData executed && request?.Headers.ContainsKey("X-Explain") == true)
                Capture?.Invoke(executed.Command);
            if (answer)
                Interlocked.Increment(ref answerCount);
        }
        public void OnCompleted() { }
        public void OnError(Exception error) => throw error;
        public void Dispose()
        {
            foreach (var item in subscriptions) item.Dispose();
        }
    }

    private sealed record Footprint(string Name, long Bytes, long Indexes);
    private async Task Sizes(string stage)
    {
        var rows = await DbContext.Database.SqlQueryRaw<Footprint>("""
            SELECT relname::text AS name, pg_total_relation_size(oid) AS bytes, pg_indexes_size(oid) AS indexes
            FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relkind = 'r'
            """).ToArrayAsync();
        output.WriteLine($"AUDIT {stage} public={rows.Sum(r => r.Bytes)} indexes={rows.Sum(r => r.Indexes)}");
        foreach (var r in rows.Where(r => r.Name is "attempts" or "live_seats" or "live_rooms" or "live_answer_batches" or "participants"
            or "daily_statistics" or "technical_statistics" or "quiz_versions" or "quiz_workspaces" or "media_assets"))
            output.WriteLine($"AUDIT {stage} {r.Name} bytes={r.Bytes} indexes={r.Indexes}");
    }

    internal static void Stats(ITestOutputHelper output, string name, IEnumerable<double> samples)
    {
        var times = samples.Order().ToArray();
        output.WriteLine($"AUDIT {name} n={times.Length} p50={times[(times.Length-1)/2]:F2} p95={times[(int)Math.Ceiling(times.Length * .95)-1]:F2} max={times[^1]:F2} ms");
    }

    private static double Ms(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    [Fact, Trait("Category", "Audit")]
    public async Task MultiRoundLoadWithImagesAndParallelEditor()
    {
        var series = Environment.GetEnvironmentVariable("QUIZ_SERIES") == "1" ? 2 : 1;
        if (Environment.GetEnvironmentVariable("QUIZ_PROCESS_AUDIT") is { Length: > 0 } scenario)
        {
            await RunProcessAudit(scenario, series);
            return;
        }
        var auditGc = Environment.GetEnvironmentVariable("QUIZ_GC_AUDIT") == "1";
        if (auditGc)
            output.WriteLine($"GC runtime={Environment.Version} server={System.Runtime.GCSettings.IsServerGC} processors={Environment.ProcessorCount}");
        for (var i = 1; i <= series; i++)
        {
            output.WriteLine($"AUDIT series={i}");
            if (auditGc) await MeasureGc();
            else await PlaySeries();
        }
    }

    // Includes the test clients. Let collections happen naturally throughout both series.
    private async Task MeasureGc()
    {
        using var process = Process.GetCurrentProcess();
        void Memory(string stage)
        {
            process.Refresh();
            var last = GC.GetGCMemoryInfo();
            output.WriteLine($"GC {stage} rss={process.WorkingSet64} processPeak={process.PeakWorkingSet64} " +
                $"managed={GC.GetTotalMemory(false)} lastGcCommitted={last.TotalCommittedBytes} " +
                $"lastGcLive={last.HeapSizeBytes - last.FragmentedBytes}");
        }

        Memory("start");
        var gen0 = GC.CollectionCount(0);
        var gen1 = GC.CollectionCount(1);
        var gen2 = GC.CollectionCount(2);
        var allocated = GC.GetTotalAllocatedBytes(true);
        var pauses = GC.GetTotalPauseDuration();
        var start = Stopwatch.GetTimestamp();
        await PlaySeries();
        var elapsed = Ms(start);
        var paused = (GC.GetTotalPauseDuration() - pauses).TotalMilliseconds;
        output.WriteLine($"GC elapsedMs={elapsed:F2} pauseMs={paused:F2} pausePct={100 * paused / elapsed:F3} " +
            $"gen0={GC.CollectionCount(0) - gen0} gen1={GC.CollectionCount(1) - gen1} gen2={GC.CollectionCount(2) - gen2} " +
            $"allocated={GC.GetTotalAllocatedBytes(true) - allocated}");
        Memory("end");
        await Task.Delay(TimeSpan.FromSeconds(5));
        Memory("idle");
    }

    private async Task PlaySeries(int? audience = null, Action<object>? sample = null)
    {
        var mode = Environment.GetEnvironmentVariable("QUIZ_AUDIT");
        var baseline = Environment.GetEnvironmentVariable("QUIZ_BASELINE") == "1";
        var (groups, seats, rounds) = audience switch
        {
            30 => (1, 30, 10),
            60 => (2, 30, 10),
            100 => (2, 50, 10),
            250 when Environment.GetEnvironmentVariable("QUIZ_SINGLE_ROOM") == "1" => (1, 250, 10),
            250 => (5, 50, 10),
            null when mode == "1" => (5, 50, 50),
            null when mode == "30" => (1, 30, 10),
            null => (1, 3, 2),
            _ => throw new ArgumentOutOfRangeException(nameof(audience))
        };
        var count = seats * groups;
        if (seats > 50)
        {
            // Only the isolated audit database uses the larger room limit.
            await DbContext.PlatformSettings.ExecuteUpdateAsync(s => s.SetProperty(p => p.PlayerLimit, seats));
        }
        var hosts = new HttpClient[groups];
        var rooms = new Room[groups];
        var gallery = server != null && Environment.GetEnvironmentVariable("QUIZ_GALLERY") == "1";
        if (gallery)
            await DbContext.PlatformSettings.ExecuteUpdateAsync(s => s.SetProperty(p => p.StorageMb, 50));
        var docs = new QuizDocument[groups];
        var players = new HttpClient[count];
        var channels = new WebSocket[groups + count];
        var answers = new ConcurrentBag<double>();
        var refresh = new ConcurrentBag<double>();
        var leaderboard = new ConcurrentBag<double>();
        var results = count == 3 || Environment.GetEnvironmentVariable("QUIZ_RESULTS") == "1";
        var timings = new Dictionary<string, ConcurrentBag<double>>
        {
            ["review"] = [], ["board"] = [], ["finished"] = []
        };
        var first = new ConcurrentBag<double>();
        var changed = new ConcurrentBag<double>();
        var saves = new List<double>();
        var reads = new ConcurrentBag<double>();
        var media = new ConcurrentBag<double>();
        var repeat = new ConcurrentBag<double>();
        long firstBytes = 0, repeatedBytes = 0, validated = 0;
        var slots = Enumerable.Range(0, count).ToArray();
        var leaders = Enumerable.Range(0, groups).ToArray();
        async Task MeasureResults(string phase, int completed)
        {
            var times = timings[phase];
            var states = await Task.WhenAll(slots.Select(async i =>
            {
                var start = Stopwatch.GetTimestamp();
                var state = await State(players[i], rooms[i % groups]);
                times.Add(Ms(start));
                return state;
            }));
            foreach (var group in slots.GroupBy(i => i % groups))
            {
                var places = new HashSet<int>();
                var attempts = new HashSet<Guid>();
                foreach (var i in group)
                {
                    var state = states[i];
                    Assert.Equal(phase, state.GetProperty("phase").GetString());
                    var personal = state.GetProperty("personal");
                    Assert.True(personal.GetProperty("correct").GetBoolean());
                    Assert.Equal(1000 * completed, personal.GetProperty("points").GetInt32());
                    var place = personal.GetProperty("place").GetInt32();
                    Assert.InRange(place, 1, seats);
                    Assert.True(places.Add(place));
                    if (phase == "review") continue;
                    var board = state.GetProperty("board");
                    Assert.Equal(Math.Min(phase == "finished" ? 3 : 5, seats), board.GetArrayLength());
                    if (place <= board.GetArrayLength())
                        Assert.Equal("P" + i, board[place - 1].GetProperty("name").GetString());
                    if (phase == "finished") Assert.True(attempts.Add(state.GetProperty("resultId").GetGuid()));
                }
            }
        }
        using var sql = server == null ? new Commands(Factory.Services.GetRequiredService<IHttpContextAccessor>()) : null;
        using var editor = await Member();
        var doc = await Document(50);
        var draft = await Create(editor, doc with { Cover = new(await Upload(editor), "Cover") });
        var initialRevision = draft.Revision;
        async Task Edit(int n)
        {
            var start = Stopwatch.GetTimestamp();
            draft = await Read<DraftResult>(await Save(editor, draft, draft.Document with { Title = $"Edit {n}" }));
            saves.Add(Ms(start));
        }
        async Task Cleanup()
        {
            if (server != null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/internal/cleanup");
                request.Headers.Add("X-Cleanup-Secret", Factory.CleanupSecret);
                using var result = await editor.SendAsync(request);
                Assert.Equal(System.Net.HttpStatusCode.Accepted, result.StatusCode);
                return;
            }
            await using var scope = Factory.Services.CreateAsyncScope();
            var pass = await scope.ServiceProvider.GetRequiredService<AdaptiveCleanup>().RunAsync(default);
            Assert.Equal(CleanupMode.Live, pass.Mode);
            Assert.True(pass.Deferred);
        }
        try
        {
            if (server == null) await Sizes("before");
            foreach (var i in leaders)
            {
                hosts[i] = await Member();
                var quiz = await Document(rounds);
                if (gallery) docs[i] = await Gallery(hosts[i], quiz, i);
                else
                {
                    var image = server == null ? await Upload(hosts[i]) : await LargeImage(hosts[i], i);
                    docs[i] = quiz with { Questions = quiz.Questions!.Select(q => q with { Image = new(image, "Picture") }).ToArray() };
                }
                rooms[i] = await Lobby(hosts[i], docs[i], new { game = false, reveal = results ? "question" : "finish" }, individual: true);
                channels[i] = await Connect(hosts[i], rooms[i]);
            }
            var admission = server != null && Environment.GetEnvironmentVariable("QUIZ_ADMISSION") == "1";
            if (admission)
                await MeasureAdmission(rooms, players, channels);
            else await Task.WhenAll(slots.Select(async i =>
            {
                players[i] = await Join(rooms[i % groups], "P" + i);
                channels[groups + i] = await Connect(players[i], rooms[i % groups]);
            }));
            var ids = rooms.Select(r => r.Id).ToArray();
            var cache = server == null ? Factory.Services.GetRequiredService<Infrastructure.Live.LiveContentCache>() : null;
            if (cache != null)
            {
                Assert.All(ids, id => Assert.NotNull(cache.Get(id)));
                var usage = cache.Usage;
                Assert.True(usage.Value > 0 && usage.Value <= usage.Limit);
                output.WriteLine($"AUDIT cacheRooms={cache.Count} estimatedBytes={usage.Value}");
            }
            else await VerifyLobby(groups, count);
            var readsBefore = await DbContext.StorageUsage.SumAsync(x => x.Reads);
            var revisions = rooms.Select(r => r.Revision).ToArray();
            var started = Stopwatch.GetTimestamp();
            long answerCommands = 0, stateCommands = 0, mediaCommands = 0;
            long CommandCount() => sql?.Count ?? 0;
            var baseCommands = CommandCount();
            var ping = Stopwatch.GetTimestamp();
            var initialMemory = Environment.WorkingSet;
            for (var n = 0; n < rounds; ++n)
            {
                if (Ms(ping) > 7000)
                {
                    await Task.WhenAll(channels.Select(s => s.SendAsync(new ArraySegment<byte>("{\"type\":6}\u001e"u8.ToArray()),
                        WebSocketMessageType.Text, true, default)));
                    ping = Stopwatch.GetTimestamp();
                }
                async Task<JsonElement[]> Advance(string command)
                {
                    var result = await Task.WhenAll(leaders.Select(i => Post(hosts[i], rooms[i].Path + command,
                        new { revision = revisions[i] })));
                    await Task.WhenAll(channels.Select(s => Event(s, "Changed")));
                    return result;
                }
                if (n > 0)
                {
                    var clicked = Stopwatch.GetTimestamp();
                    var board = await Advance("/next");
                    await Task.WhenAll(leaders.Select(async i =>
                    {
                        var latest = await State(hosts[i], rooms[i]);
                        leaderboard.Add(Ms(clicked));
                        Assert.Equal("board", latest.GetProperty("phase").GetString());
                        Assert.Equal(Math.Min(5, seats), latest.GetProperty("board").GetArrayLength());
                    }));
                    revisions = board.Select(x => x.GetProperty("revision").GetInt64()).ToArray();
                    if (results) await MeasureResults("board", n);
                }
                var current = await Advance(n == 0 ? "/start" : "/next");
                if (admission && n == 0)
                    await MeasureReconnect(rooms, players, channels);
                var before = CommandCount();
                await Task.WhenAll(slots.Select(async i =>
                {
                    var k = i % groups;
                    var start = Stopwatch.GetTimestamp();
                    var state = await State(players[i], rooms[k]);
                    reads.Add(Ms(start));
                    Assert.Equal(docs[k].Questions![n].Id, state.GetProperty("question").GetProperty("id").GetGuid());
                }));
                stateCommands += CommandCount() - before;
                var afterState = server?.PeakBytes;
                before = CommandCount();
                if (gallery)
                {
                    var requests = slots.SelectMany(i => GalleryRequests(players[i], rooms[i % groups],
                        docs[i % groups].Questions![n])).ToArray();
                    var files = await Task.WhenAll(requests.Select(r => Download(r, media)));
                    firstBytes += files.Sum(f => f.Bytes);
                    var checks = await Task.WhenAll(requests.Select((r, i) => Download(r, repeat, files[i].Tag)));
                    repeatedBytes += checks.Sum(f => f.Bytes);
                    validated += checks.Count(f => f.Bytes == 0);
                }
                else await Task.WhenAll(slots.Select(async i =>
                {
                    var k = i % groups;
                    var start = Stopwatch.GetTimestamp();
                    var image = docs[k].Questions![n].Image!.AssetId;
                    var bytes = await players[i].GetByteArrayAsync($"{rooms[k].Path}/live/media/{image}");
                    media.Add(Ms(start));
                    Assert.True(bytes.Length > 0);
                    if (server != null)
                    {
                        Assert.InRange(bytes.Length, 256 * 1024, QuizLimits.ImageBytes);
                        if (i == 0 && n == 0) output.WriteLine($"PROCESS imageBytes={bytes.Length}");
                    }
                }));
                mediaCommands += CommandCount() - before;
                var afterImages = server?.PeakBytes;
                var background = n % 5 == 0 ? Cleanup() : Task.CompletedTask;
                var edit = Edit(n);
                var wave = Stopwatch.GetTimestamp();
                var events = leaders.Select(async i =>
                {
                    await Event(channels[i], "Progress");
                    first.Add(Ms(wave));
                    await Event(channels[i], "Changed");
                    changed.Add(Ms(wave));
                    var state = await State(hosts[i], rooms[i]);
                    refresh.Add(Ms(wave));
                    revisions[i] = state.GetProperty("revision").GetInt64();
                    Assert.Equal(n == rounds - 1 ? "finished" : "review", state.GetProperty("phase").GetString());
                    Assert.Equal(seats, state.GetProperty("distribution").GetProperty("total").GetInt32());
                }).ToArray();
                before = CommandCount();
                await Task.WhenAll(slots.Select(async i =>
                {
                    var k = i % groups;
                    var start = Stopwatch.GetTimestamp();
                    await Post(players[i], rooms[k].Path + "/answers", Answer(current[k], docs[k].Questions![n]));
                    answers.Add(Ms(start));
                }));
                await Task.WhenAll(events);
                await Task.WhenAll(edit, background);
                answerCommands += CommandCount() - before;
                await Task.WhenAll(slots.Select(i => Event(channels[i + groups], "Changed")));
                if (results) await MeasureResults(n == rounds - 1 ? "finished" : "review", n + 1);
                if (server != null)
                    output.WriteLine($"PEAK round={n + 1} state={afterState} images={afterImages} answers={server.PeakBytes}");
                if (server == null && (n % 10 == 9 || n == rounds - 1))
                    output.WriteLine($"AUDIT rounds={n + 1} elapsedMs={Ms(started):F0} rss={Environment.WorkingSet} heap={GC.GetTotalMemory(false)}");
            }
            if (sql != null)
            {
                output.WriteLine($"AUDIT initialRss={initialMemory} commands={sql.Count-baseCommands} questions={stateCommands} media={mediaCommands} answerWave={answerCommands} answersOnly={sql.AnswerCount}");
                var minBatches = (seats + Infrastructure.Live.LiveSignal.MaxBatchSize - 1) / Infrastructure.Live.LiveSignal.MaxBatchSize;
                Assert.True(sql.AnswerCount >= 3L * rounds * groups * minBatches);
            }
            Stats(output, "answer", answers);
            Stats(output, "save", saves);
            Stats(output, "hostProgress", first);
            Stats(output, "hostChanged", changed);
            Stats(output, "hostFresh", refresh);
            Stats(output, "hostBoard", leaderboard);
            if (results)
                foreach (var (phase, samples) in timings) Stats(output, phase, samples);
            Stats(output, "questions", reads);
            Stats(output, "images", media);
            var storageReads = await DbContext.StorageUsage.SumAsync(x => x.Reads) - readsBefore;
            sample?.Invoke(new
            {
                answers = Summary(answers), questions = Summary(reads), images = Summary(media),
                edits = Summary(saves), boards = Summary(leaderboard), storageReads
            });
            output.WriteLine($"AUDIT imageRequests={media.Count + repeat.Count} storageReads={storageReads}");
            Assert.InRange(storageReads, groups, media.Count + repeat.Count);
            if (gallery)
            {
                Stats(output, "repeat", repeat);
                output.WriteLine($"GALLERY firstBytes={firstBytes} repeatedBytes={repeatedBytes} validated={validated}");
                Assert.Equal(count * rounds * 7, media.Count);
                Assert.Equal(media.Count, validated);
                Assert.Equal(0, repeatedBytes);
            }
            Assert.Equal(count, await DbContext.Attempts.CountAsync(a => ids.Contains(a.RunId) && a.Points == 1000 * rounds));
            Assert.Equal(initialRevision + rounds, draft.Revision);
            if (server != null)
            {
                await VerifyFinish();
                return;
            }
            Assert.All(ids, id => Assert.Null(cache!.Get(id)));
            await Sizes("after");
            var history = await DbContext.Database.SqlQueryRaw<long>(
                """SELECT coalesce(sum(pg_column_size(history)), 0)::bigint AS "Value" FROM live_seats""").SingleAsync();
            output.WriteLine($"AUDIT historyBytes={history}");
            await using var scope = Factory.Services.CreateAsyncScope();
            var pass = await scope.ServiceProvider.GetRequiredService<AdaptiveCleanup>().RunAsync(default);
            Assert.NotEqual(CleanupMode.Live, pass.Mode);
            if (!baseline) await Factory.Services.GetRequiredService<MonitoringStore>().FlushAsync(default);
            Assert.Equal(baseline ? 0 : count, await DbContext.DailyStatistics.Where(s => DbContext.PlayRuns
                .Any(r => ids.Contains(r.Id) && r.QuizId == s.QuizId)).SumAsync(s => s.Completed));
            await Sizes("folded");
            var snapshot = await DbContext.Database.SqlQueryRaw<long>("""
                SELECT COALESCE(sum(pg_column_size(s)),0)::bigint AS "Value" FROM live_seats s
                """).SingleAsync();
            var retained = await DbContext.Database.SqlQueryRaw<long>("""
                SELECT COALESCE(sum(pg_column_size(state)),0)::bigint AS "Value" FROM attempts
                """).SingleAsync();
            output.WriteLine($"AUDIT liveRowsBytes={snapshot} attemptStateBytes={retained}");
        }
        finally
        {
            foreach (var socket in channels) socket?.Dispose();
            foreach (var client in players.Concat(hosts)) client?.Dispose();
        }
    }
}

public sealed class AnalyticsLoadTests(IntegrationTestWebFactory factory, ITestOutputHelper output) : PlayApiTest(factory)
{
    [Fact, Trait("Category", "Audit")]
    public async Task EditorAndCatalogDuringAggregation()
    {
        var full = Environment.GetEnvironmentVariable("QUIZ_AUDIT") == "1";
        var iterations = full ? 150 : 5;
        using var author = await Member();
        using var visitor = await Visitor();
        var seed = await Document();
        var quiz = await Create(author, seed);
        await Publish(author, quiz);
        var attempt = AttemptPath(await Start(visitor, quiz.Id));
        await Post(visitor, attempt + "/answers", Pick(seed.Questions!.Single()));
        var template = await Document(50);
        var image = new ImageUse(await Upload(author), "Diagram");
        var draft = await Create(author, template with
        {
            Cover = image,
            Questions = template.Questions!.Select(q => q with { Image = image }).ToArray()
        });
        var initial = draft.Revision;
        using var sql = new LiveLoadTests.Commands();

        async Task Probe(string stage, int times)
        {
            var writes = new List<double>();
            var catalogs = new List<double>();
            var reads = new List<double>();
            long writeSql = 0, catalogSql = 0, readSql = 0;
            for (var i = 0; i < times; i++)
            {
                var edited = draft.Document with { Title = $"Autosave {stage} {i}" };
                var before = sql.Count;
                var start = Stopwatch.GetTimestamp();
                draft = await Read<DraftResult>(await Save(author, draft, edited));
                writes.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                writeSql += sql.Count - before;
                Assert.Equal(edited.Title, draft.Document.Title);
                before = sql.Count;
                start = Stopwatch.GetTimestamp();
                var page = await Get(visitor, Root);
                catalogs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                catalogSql += sql.Count - before;
                Assert.Equal(1, page.GetProperty("total").GetInt32());
                before = sql.Count;
                start = Stopwatch.GetTimestamp();
                var saved = await Read<DraftResult>(await author.GetAsync($"{Root}/{draft.Id}/draft"));
                reads.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                readSql += sql.Count - before;
                Assert.Equal(draft.Revision, saved.Revision);
            }
            output.WriteLine($"AUDIT {stage} SQL save={writeSql} catalog={catalogSql} draft={readSql}");
            LiveLoadTests.Stats(output, stage + "Save", writes);
            LiveLoadTests.Stats(output, stage + "Catalog", catalogs);
            LiveLoadTests.Stats(output, stage + "Draft", reads);
        }

        var warmup = full ? 25 : 1;
        await Probe("warm", warmup);
        var total = full ? 500 : 25;
        // Use the actual schema of a completed attempt. Vary keys and dates for the rollup.
        await DbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO attempts
            SELECT (jsonb_populate_record(a,jsonb_build_object('id', gen_random_uuid(),
                'request_id', gen_random_uuid(), 'repeat', true,
                'started_at', a.started_at - interval '1 day' * (i % 14),
                'finished_at', a.finished_at - interval '1 day' * (i % 14)))).*
            FROM attempts a CROSS JOIN generate_series(1, {total - 1}) i;
            INSERT INTO reserved_codes(code, release_at)
            SELECT lpad(n::text,6,'0'), now() - interval '1 hour' FROM generate_series(1,90) n
            ON CONFLICT DO NOTHING;
            """);
        await Probe("idle", iterations);
        await using var scope = Factory.Services.CreateAsyncScope();
        var cleanup = scope.ServiceProvider.GetRequiredService<AdaptiveCleanup>();
        var baseline = Environment.GetEnvironmentVariable("QUIZ_BASELINE") == "1";
        async Task Aggregate()
        {
            var start = Stopwatch.GetTimestamp();
            var run = cleanup.RunAsync(default);
            if (!baseline)
            {
                var cold = await Get(Client, "/api/admin/analytics?period=30d");
                var first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var cachedStart = Stopwatch.GetTimestamp();
                var cached = await Get(Client, "/api/admin/analytics?period=30d");
                output.WriteLine($"AUDIT cold={first:F2} cached={Stopwatch.GetElapsedTime(cachedStart).TotalMilliseconds:F2}");
                Assert.Equal(cold.GetProperty("generatedAt").GetDateTime(), cached.GetProperty("generatedAt").GetDateTime());
                Assert.Equal(total, cold.GetProperty("current").GetProperty("metrics").GetProperty("completed").GetInt32());
                await Factory.Services.GetRequiredService<MonitoringStore>().FlushAsync(default);
            }
            var pass = await run;
            output.WriteLine($"AUDIT cleanup={pass.Mode} batches={pass.Batches} elapsed={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms");
            Assert.False(pass.Deferred);
        }
        await Task.WhenAll(Aggregate(), Probe("busy", iterations));
        await Probe("settled", iterations);
        Assert.Equal(initial + warmup + 3 * iterations, draft.Revision);
        Assert.False(await DbContext.ReservedCodes.AnyAsync(c => c.ReleaseAt <= DateTime.UtcNow));
        Assert.Equal(baseline ? 0 : total, await DbContext.DailyStatistics.SumAsync(s => s.Completed));
    }
}
