using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Live;
using Infrastructure.Live;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

// The test host only seeds the isolated database. Each Kestrel process owns its own sockets.
public sealed class LiveRecoveryTests(IntegrationTestWebFactory factory) : LiveApiTest(factory)
{
    private AuditServer? server;

    public override Task InitializeAsync()
    {
        Factory.SeedOnly = true;
        return base.InitializeAsync();
    }

    protected override Task<WebSocket> OpenSocket(string ticket, CancellationToken token)
        => server?.ConnectAsync(ticket, token) ?? base.OpenSocket(ticket, token);

    private async Task<HttpClient> Resume(CookieContainer cookies)
    {
        var client = server!.Client(cookies);
        await RefreshCsrfAsync(client);
        return client;
    }

    private static async Task Until(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!await condition()) await Task.Delay(40, timeout.Token);
    }

    [Fact]
    public async Task One_confirmed_answer_closes_after_grace_and_grades_only_the_latest_draft_without_bonus()
    {
        using var host = await Member();
        var q = new Prompt(Guid.NewGuid(), "text", "Capital?", Accepted: ["Kyiv"], Seconds: 60);
        var room = await Lobby(host, (await Document()) with { Questions = [q] });
        using var h = await Connect(host, room);
        using var one = await Join(room, "One");
        using var two = await Join(room, "Two");
        using var a = await Connect(one, room);
        using var b = await Connect(two, room);
        var round = (await Post(host, room.Path + "/start", new { room.Revision })).GetProperty("revision");
        object Input(string text, int revision, bool confirm) => new
        {
            round, input = new { questionId = q.Id, requestId = Guid.NewGuid(), revision, confirm, answer = new { text } }
        };
        await Post(one, room.Path + "/answers", Input("Kyiv", 0, true));
        await Post(two, room.Path + "/answers", Input("Lviv", 0, false));
        await Post(two, room.Path + "/answers", Input("Kyiv", 1, false));
        b.Abort();
        var seats = DbContext.LiveSeats.AsNoTracking().Where(s => s.RunId == room.Id);
        await Until(() => seats.AnyAsync(s => s.Name == "Two" && s.LeftAt != null));
        var rooms = DbContext.LiveRooms.AsNoTracking().Where(r => r.Id == room.Id);
        var left = (await seats.SingleAsync(s => s.Name == "Two")).LeftAt!.Value;
        Assert.Equal(left.AddSeconds(10), (await rooms.SingleAsync()).NextCheck);
        Assert.Equal("question", (await State(host, room)).GetProperty("phase").GetString());
        var past = DateTime.UtcNow.AddSeconds(-11);
        await seats.Where(s => s.Name == "Two").ExecuteUpdateAsync(u => u.SetProperty(s => s.LeftAt, past));
        await rooms.ExecuteUpdateAsync(u => u.SetProperty(r => r.OpenedAt, past.AddSeconds(-2))
            .SetProperty(r => r.StartedAt, past.AddSeconds(-2)).SetProperty(r => r.NextCheck, past.AddSeconds(10)));
        Assert.Equal("finished", (await State(one, room)).GetProperty("phase").GetString());
        Assert.Equal(500, (await seats.SingleAsync(s => s.Name == "Two")).Points);
        Assert.True((await seats.SingleAsync(s => s.Name == "One")).Points > 500);
        Assert.Equal(2, await DbContext.Attempts.CountAsync(t => t.RunId == room.Id && t.Correct == 1));
        Assert.Equal(Conflict, (await two.PostAsJsonAsync(room.Path + "/live-token", new { })).StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public async Task Zero_of_zero_waits_for_the_host_or_the_actual_deadline(int seconds)
    {
        using var host = await Member();
        var q = Question() with { Seconds = seconds };
        var room = await Lobby(host, (await Document()) with { Questions = [q] });
        using var h = await Connect(host, room);
        using var guest = await Join(room, "One");
        using var socket = await Connect(guest, room);
        var seatId = (await State(host, room)).GetProperty("lobby")[0].GetProperty("id");
        var revision = (await Post(host, room.Path + "/start", new { room.Revision })).GetProperty("revision");
        await Post(host, room.Path + "/remove", new { revision, seatId });
        var rooms = DbContext.LiveRooms.Where(r => r.Id == room.Id);
        var past = DateTime.UtcNow.AddSeconds(-1);
        await rooms.ExecuteUpdateAsync(u => u.SetProperty(r => r.NextCheck, past));
        var state = await State(host, room);
        Assert.Equal("question", state.GetProperty("phase").GetString());
        Assert.Equal(0, state.GetProperty("progress").GetProperty("total").GetInt32());
        Assert.Equal(0, state.GetProperty("progress").GetProperty("answered").GetInt32());
        if (seconds == 0)
            await Post(host, room.Path + "/close-question", new { revision, questionId = q.Id, confirm = true });
        else
            await rooms.ExecuteUpdateAsync(u => u.SetProperty(r => r.NextCheck, past).SetProperty(r => r.Deadline, past));
        Assert.Equal("finished", (await State(host, room)).GetProperty("phase").GetString());
    }

    [Fact]
    public async Task Restart_after_an_overdue_round_counts_host_pause_from_the_deadline_once()
    {
        using var host = await Member();
        var room = await Lobby(host, await Document(2));
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var s = await Connect(player, room);
        await Post(host, room.Path + "/start", new { room.Revision });
        var elapsed = DateTime.UtcNow.AddMinutes(-6);
        var rooms = DbContext.LiveRooms.AsNoTracking().Where(r => r.Id == room.Id);
        await rooms.ExecuteUpdateAsync(u => u.SetProperty(r => r.OpenedAt, elapsed.AddSeconds(-30))
            .SetProperty(r => r.StartedAt, elapsed.AddSeconds(-30))
            .SetProperty(r => r.NextCheck, elapsed).SetProperty(r => r.Deadline, elapsed));
        await using var scope = Factory.Services.CreateAsyncScope();
        var game = scope.ServiceProvider.GetRequiredService<LiveGame>();
        await game.CheckAsync(true, default);
        await game.CheckAsync(true, default);
        Assert.Equal("host-timeout", (await rooms.SingleAsync()).Reason);
        Assert.Equal(1, await DbContext.PlayRuns.Where(r => r.Id == room.Id).Select(r => r.HostLosses).SingleAsync());
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == room.Id));
    }

    [Fact]
    public async Task Restart_mid_question_and_during_final_write_preserves_a_single_result()
    {
        var hostCookies = new CookieContainer();
        var playerCookies = new CookieContainer();
        await using var first = new AuditServer();
        server = first;
        await first.StartAsync(Factory);
        using var host = await Member(first.Client(hostCookies));
        var q = new Prompt(Guid.NewGuid(), "text", "Capital?", Accepted: ["Kyiv"], Seconds: 120);
        var room = await Lobby(host, (await Document()) with { Questions = [q] },
            new { game = false, reveal = "question" });
        using var h = await Connect(host, room);
        using var player = await Resume(playerCookies);
        await Post(player, "/api/runs/join", new { room.Code, name = "One" });
        using var socket = await Connect(player, room);
        var start = await Post(host, room.Path + "/start", new { room.Revision });
        var round = start.GetProperty("revision").GetInt64();
        var requestId = Guid.NewGuid();
        var draft = new
        {
            round, input = new { questionId = q.Id, requestId, revision = 0, confirm = false, answer = new { text = "Kyiv" } }
        };
        await Post(player, room.Path + "/answers", draft);
        var deadline = (await State(player, room)).GetProperty("deadline").GetDateTime();
        await first.CrashAsync();

        await using var second = new AuditServer();
        server = second;
        await second.StartAsync(Factory);
        var seats = DbContext.LiveSeats.AsNoTracking().Where(s => s.RunId == room.Id);
        var rooms = DbContext.LiveRooms.AsNoTracking().Where(r => r.Id == room.Id);
        Assert.Null((await rooms.SingleAsync()).HostConnection);
        Assert.Null((await seats.SingleAsync()).Connection);
        using var host2 = await Resume(hostCookies);
        using var player2 = await Resume(playerCookies);
        using var h2 = await Connect(host2, room);
        using var s2 = await Connect(player2, room);
        var restored = await State(player2, room);
        Assert.Equal(deadline, restored.GetProperty("deadline").GetDateTime());
        Assert.Equal(requestId, restored.GetProperty("saved").GetProperty("requestId").GetGuid());
        Assert.True((await Post(player2, room.Path + "/answers", draft)).GetProperty("replay").GetBoolean());
        Assert.Equal(Conflict, (await host2.PostAsJsonAsync(room.Path + "/start", new { room.Revision })).StatusCode);

        var final = new
        {
            round, input = new { questionId = q.Id, requestId = Guid.NewGuid(), revision = 1,
                confirm = true, answer = new { text = "Kyiv" } }
        };
        // Hold the final INSERT until the process dies, without a timing assumption about grading.
        await using (var barrier = await DbContext.Database.BeginTransactionAsync())
        {
            await DbContext.Database.ExecuteSqlRawAsync("LOCK TABLE attempts IN ACCESS EXCLUSIVE MODE");
            var pending = player2.PostAsJsonAsync(room.Path + "/answers", final);
            await Until(() => DbContext.Database.SqlQueryRaw<bool>(
                """SELECT EXISTS (SELECT 1 FROM pg_locks WHERE relation = 'attempts'::regclass AND NOT granted AND mode = 'RowExclusiveLock') AS "Value" """)
                .SingleAsync());
            await second.CrashAsync();
            await barrier.RollbackAsync();
            await Assert.ThrowsAnyAsync<HttpRequestException>(() => pending);
        }
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == room.Id));
        Assert.False(await DbContext.Participants.AnyAsync(p => p.Scope == room.Id));
        await using var third = new AuditServer();
        server = third;
        await third.StartAsync(Factory);
        using var host3 = await Resume(hostCookies);
        using var player3 = await Resume(playerCookies);
        using var h3 = await Connect(host3, room);
        using var s3 = await Connect(player3, room);
        Assert.Equal(deadline, (await rooms.SingleAsync()).Deadline);
        Assert.Equal(1, await seats.CountAsync());
        var answer = await Post(player3, room.Path + "/answers", final);
        Assert.Equal("finished", answer.GetProperty("phase").GetString());
        Assert.True((await Post(player3, room.Path + "/answers", final)).GetProperty("replay").GetBoolean());
        var result = await DbContext.Attempts.SingleAsync(a => a.RunId == room.Id);
        Assert.Equal(1000, result.Points);
        var summary = await DbContext.Participants.SingleAsync(p => p.Scope == room.Id);
        Assert.Equal(1, summary.Completed);
        Assert.Equal(result.Points, summary.TotalPoints);
        Assert.Equal(result.Id, (await State(player3, room)).GetProperty("resultId").GetGuid());
    }

    [Fact]
    public async Task Storage_timeouts_at_startup_and_host_disconnect_recover_without_a_client_request()
    {
        await using var api = new AuditServer();
        server = api;
        // Force the first startup scan to time out. No live traffic may arrive before the retry.
        await using (var barrier = await DbContext.Database.BeginTransactionAsync())
        {
            await DbContext.Database.ExecuteSqlRawAsync("LOCK TABLE live_rooms IN ACCESS EXCLUSIVE MODE");
            var starting = api.StartAsync(Factory, commandTimeout: 2);
            Task<bool> Waiting() => DbContext.Database.SqlQueryRaw<bool>(
                """SELECT EXISTS (SELECT 1 FROM pg_locks WHERE relation = 'live_rooms'::regclass AND NOT granted AND mode = 'AccessShareLock') AS "Value" """)
                .SingleAsync();
            await Until(Waiting);
            await Until(async () => !await Waiting());
            Assert.False(starting.IsCompletedSuccessfully);
            await barrier.RollbackAsync();
            await starting;
        }
        using var host = await Member(api.Client());
        var q = Question() with { Seconds = 0 };
        var room = await Lobby(host, (await Document()) with { Questions = [q] });
        using var h = await Connect(host, room);
        using var player = await Resume(new CookieContainer());
        await Post(player, "/api/runs/join", new { room.Code, name = "Guest" });
        using var socket = await Connect(player, room);
        var start = await Post(host, room.Path + "/start", new { room.Revision });
        var answer = Answer(start, q);
        await using (var barrier = await DbContext.Database.BeginTransactionAsync())
        {
            await DbContext.Database.ExecuteSqlRawAsync("LOCK TABLE live_rooms IN ACCESS EXCLUSIVE MODE");
            h.Abort();
            await Until(() => DbContext.Database.SqlQueryRaw<bool>(
                """SELECT EXISTS (SELECT 1 FROM pg_locks WHERE relation = 'live_rooms'::regclass AND NOT granted AND mode = 'RowShareLock') AS "Value" """)
                .SingleAsync());
            using var response = await player.PostAsJsonAsync(room.Path + "/answers", answer);
            Assert.Equal(ServiceUnavailable, response.StatusCode);
            Assert.Equal(TimeSpan.FromSeconds(3), response.Headers.RetryAfter?.Delta);
            await barrier.RollbackAsync();
        }
        await Until(() => DbContext.LiveRooms.AnyAsync(r => r.Id == room.Id && r.PausedAt != null));
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == room.Id));
        Assert.Equal(Conflict, (await player.PostAsJsonAsync(room.Path + "/answers", answer)).StatusCode);
        using var back = await Connect(host, room);
        Assert.Equal(JsonValueKind.Null, (await State(player, room)).GetProperty("pausedAt").ValueKind);
        await Post(player, room.Path + "/answers", answer);
        Assert.Equal(1, await DbContext.Attempts.CountAsync(a => a.RunId == room.Id && a.Correct == 1));
    }
}
