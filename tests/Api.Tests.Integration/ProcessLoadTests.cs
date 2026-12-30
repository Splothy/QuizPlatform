using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text.Json;
using Application.Administration;
using Domain.Quizzes.Editor;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace Api.Tests.Integration;

public sealed partial class LiveLoadTests
{
    private AuditServer? server;
    private HttpClient monitor = null!;
    private MonitoringReport beforeGame = null!;

    public override Task InitializeAsync()
    {
        Factory.SeedOnly = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("QUIZ_PROCESS_AUDIT"));
        return base.InitializeAsync();
    }

    protected override HttpClient Guest() => server?.Client() ?? base.Guest();

    protected override Task<WebSocket> OpenSocket(string ticket, CancellationToken token)
        => server?.ConnectAsync(ticket, token) ?? base.OpenSocket(ticket, token);

    private async Task RunProcessAudit(string scenario, int series)
    {
        int[] sizes = scenario switch
        {
            "uploads" or "soak" => [],
            "all" => [30, 60, 100, 250],
            "30" or "60" or "100" or "250" => [int.Parse(scenario)],
            _ => throw new ArgumentException("QUIZ_PROCESS_AUDIT must be 30, 60, 100, 250, all, uploads or soak.")
        };
        await using var api = new AuditServer();
        await api.StartAsync(Factory);
        server = api;
        using var owner = api.Client();
        monitor = owner;
        await LoginOwnerAsync(owner);
        if (scenario == "soak")
        {
            await SoakAsync();
            return;
        }
        if (scenario == "uploads")
        {
            var batch = Enumerable.Range(1, 5).Select(seed => Png(seed, 1500, 1390)).ToArray();
            Assert.All(batch, bytes => Assert.InRange(bytes.Length, 6 * 1024 * 1024, QuizLimits.UploadBytes));
            var initial = server.PeakBytes;
            var start = Stopwatch.GetTimestamp();
            var ids = await Task.WhenAll(batch.Select(bytes => UploadPng(owner, bytes, lossless: false)));
            var elapsed = Ms(start);
            var sizesOnDisk = await DbContext.MediaAssets.Where(a => ids.Contains(a.Id)).Select(a => a.SizeBytes).ToListAsync();
            Assert.Equal(batch.Length, sizesOnDisk.Count);
            Assert.All(sizesOnDisk, length => Assert.InRange(length, 1, QuizLimits.ImageBytes));
            output.WriteLine($"UPLOAD input={batch.Sum(b => b.Length)} stored={sizesOnDisk.Sum()} elapsedMs={elapsed:F0} " +
                $"initialPeak={initial} peak={server.PeakBytes}");
            return;
        }
        foreach (var size in sizes)
        for (var i = 1; i <= series; i++)
        {
            output.WriteLine($"PROCESS players={size} series={i} pinnedCpu={server.PinnedCpu}");
            beforeGame = await Report();
            var cpu = server.CpuTime;
            var start = Stopwatch.GetTimestamp();
            await PlaySeries(size);
            output.WriteLine($"PROCESS elapsedMs={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} cpuMs={(server.CpuTime - cpu).TotalMilliseconds:F0}");
        }
    }

    private async Task<MonitoringReport> Report()
        => await Read<MonitoringReport>(await monitor.GetAsync("/api/admin/monitoring"));

    private async Task Wave(string name, int count, Func<int, Task> action)
    {
        var samples = new double[count];
        await Task.WhenAll(Enumerable.Range(0, count).Select(async i =>
        {
            var start = Stopwatch.GetTimestamp();
            await action(i);
            samples[i] = Ms(start);
        }));
        Stats(output, name, samples);
    }

    private async Task MeasureAdmission(Room[] rooms, HttpClient[] players, WebSocket[] channels)
    {
        await Task.WhenAll(Enumerable.Range(0, players.Length).Select(i =>
            RefreshCsrfAsync(players[i] = Guest())));
        await Wave("join", players.Length, i => Post(players[i], "/api/runs/join",
            new { rooms[i % rooms.Length].Code, name = "P" + i }));
        await Wave("connect", players.Length, async i =>
            channels[rooms.Length + i] = await Connect(players[i], rooms[i % rooms.Length]));
    }

    private async Task MeasureReconnect(Room[] rooms, HttpClient[] players, WebSocket[] channels)
    {
        var ids = rooms.Select(r => r.Id).ToArray();
        var seats = DbContext.LiveSeats.AsNoTracking().Where(s => ids.Contains(s.RunId));
        var active = DbContext.LiveRooms.AsNoTracking().Where(r => ids.Contains(r.Id)).OrderBy(r => r.Id)
            .Select(r => new { r.Revision, r.Deadline });
        var before = await seats.ToDictionaryAsync(s => s.Id, s => s.Connection);
        var deadlines = await active.ToArrayAsync();
        Assert.Equal(players.Length, before.Count);
        foreach (var socket in channels.Skip(rooms.Length))
        {
            socket.Abort();
            socket.Dispose();
        }
        await Wave("reconnect", players.Length, async i =>
            channels[rooms.Length + i] = await Connect(players[i], rooms[i % rooms.Length]));
        var after = await seats.ToArrayAsync();
        Assert.Equal(players.Length, after.Length);
        Assert.All(after, s =>
        {
            Assert.NotNull(s.Connection);
            Assert.NotEqual(before[s.Id], s.Connection);
            Assert.Null(s.LeftAt);
        });
        Assert.Equal(deadlines, await active.ToArrayAsync());
        Assert.Equal(players.Length, await DbContext.PlayRuns.Where(r => ids.Contains(r.Id))
            .SumAsync(r => r.Reconnects ?? 0));
    }

    private async Task VerifyLobby(int groups, int players)
    {
        var report = await Report();
        Assert.Equal(groups, report.Runtime.CachedRooms);
        Assert.Equal(players + groups, report.SignalRConnections);
        Assert.Equal(players + groups, report.Runtime.OpenLiveTransports);
        output.WriteLine($"PROCESS rooms={groups} connected={report.SignalRConnections} initial={beforeGame.Runtime.WorkingSetBytes.Value} lobby={report.Runtime.WorkingSetBytes.Value}");
    }

    private async Task VerifyFinish()
    {
        var end = await Report();
        await Task.Delay(TimeSpan.FromSeconds(5));
        var idle = await Report();
        var dbPeak = await Factory.PostgresPeakBytesAsync();
        output.WriteLine($"PROCESS peak={idle.Runtime.PeakWorkingSetBytes} end={end.Runtime.WorkingSetBytes.Value} idle={idle.Runtime.WorkingSetBytes.Value} " +
            $"heap={idle.Runtime.ManagedHeapBytes} postgresPeak={dbPeak} transports={idle.Runtime.OpenLiveTransports} " +
            $"errors={idle.Api.ClientErrors + idle.Api.ServerErrors - beforeGame.Api.ClientErrors - beforeGame.Api.ServerErrors} cleanup={idle.LastCleanup?.Mode}");
        Assert.Equal(0, idle.SignalRConnections);
        Assert.Equal(0, idle.Runtime.OpenLiveTransports);
        Assert.Equal(0, idle.Runtime.CachedRooms);
        Assert.Equal(beforeGame.Api.ClientErrors, idle.Api.ClientErrors);
        Assert.Equal(beforeGame.Api.ServerErrors, idle.Api.ServerErrors);
        Assert.NotNull(idle.LastCleanup);
        Assert.Equal("Live", idle.LastCleanup.Mode);
        Assert.True(idle.LastCleanup.At > (beforeGame.LastCleanup?.At ?? DateTime.MinValue));
    }

    private async Task<QuizDocument> Gallery(HttpClient host, QuizDocument quiz, int group)
    {
        var files = new List<Guid>();
        var start = Stopwatch.GetTimestamp();
        foreach (var batch in Enumerable.Range(group * 1000, quiz.Questions!.Length * 7).Chunk(5))
            files.AddRange(await Task.WhenAll(batch.Select(seed => LargeImage(host, seed))));
        Assert.Equal(files.Count, files.Distinct().Count());
        output.WriteLine($"GALLERY uploads={files.Count} elapsedMs={Ms(start):F0} peak={server!.PeakBytes}");
        return quiz with
        {
            Questions = quiz.Questions.Select((q, n) => q with
            {
                Image = new(files[n * 7], "Picture"),
                Options = Enumerable.Range(1, 6).Select(j => new Choice(Guid.NewGuid(), $"Option {j}",
                    new(files[n * 7 + j], $"Picture {j}"), Correct: j == 1)).ToArray()
            }).ToArray()
        };
    }

    private static IEnumerable<(HttpClient Client, string Path)> GalleryRequests(HttpClient player, Room room, Prompt q)
        => q.Options!.Select(o => o.Image).Prepend(q.Image)
            .Select(image => (player, $"{room.Path}/live/media/{image!.AssetId}"));

    private static async Task<(long Bytes, EntityTagHeaderValue? Tag)> Download(
        (HttpClient Client, string Path) file, ConcurrentBag<double> samples, EntityTagHeaderValue? tag = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, file.Path) { Version = HttpVersion.Version20 };
        if (tag != null) request.Headers.IfNoneMatch.Add(tag);
        var start = Stopwatch.GetTimestamp();
        using var response = await file.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        await response.Content.CopyToAsync(Stream.Null);
        samples.Add(Ms(start));
        if (tag != null)
        {
            Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
            Assert.Equal(tag, response.Headers.ETag);
            return (0, tag);
        }
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var length = response.Content.Headers.ContentLength ?? 0;
        Assert.InRange(length, 256 * 1024, QuizLimits.ImageBytes);
        return (length, response.Headers.ETag);
    }

    private static Task<Guid> LargeImage(HttpClient owner, int seed)
    {
        // Keep the served payload near 410 KiB in both modes, even for incompressible noise.
        var lossless = Environment.GetEnvironmentVariable("QUIZ_LOSSLESS") == "1";
        return UploadPng(owner, lossless ? Png(seed, 384, 360) : Png(seed, 960, 640), lossless);
    }

    private static byte[] Png(int seed, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        var pixels = new SKColor[bitmap.Width * bitmap.Height];
        var random = new Random(seed);
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = new SKColor((uint)random.Next(1 << 24) | 0xff000000);
        bitmap.Pixels = pixels;
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static async Task<Guid> UploadPng(HttpClient owner, byte[] bytes, bool lossless)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", "question.png");
        var url = lossless ? "/api/media" : "/api/media?lossless=false";
        return (await Read<JsonElement>(await owner.PostAsync(url, form))).GetProperty("id").GetGuid();
    }
}
