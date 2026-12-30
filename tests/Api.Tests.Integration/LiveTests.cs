using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Diagnostics;
using Xunit.Abstractions;
using System.Text;
using System.Text.Json;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Live;
using Application.Quizzes.Editor;
using Infrastructure.Administration;
using Infrastructure.Live;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public abstract partial class LiveApiTest(IntegrationTestWebFactory factory) : QuizApiTest(factory)
{
    protected sealed record Room(Guid Id, string Code, Guid Key, long Revision)
    {
        public string Path => $"/api/runs/{Id}";
    }

    protected static Task<JsonElement> Post(HttpClient client, string path, object body)
        => Send(client.PostAsJsonAsync(path, body));

    protected static async Task<JsonElement> Send(Task<HttpResponseMessage> task)
        => await Read<JsonElement>(await task);

    protected static Task<JsonElement> State(HttpClient client, Room room)
        => Send(client.GetAsync(room.Path + "/live"));

    protected async Task<Room> Lobby(HttpClient host, QuizDocument doc, object? rules = null, bool individual = false)
    {
        var d = await Create(host, doc);
        await Publish(host, d, "private");
        var data = await Post(host, $"{Root}/{d.Id}/runs", new
        {
            live = new { lateJoin = true, individual }, rules = rules ?? new { reveal = "question" }
        });
        return data.GetProperty("run").Deserialize<Room>(JsonSerializerOptions.Web)!;
    }

    protected async Task<HttpClient> Join(Room room, string name)
    {
        var client = Guest();
        await RefreshCsrfAsync(client);
        await Post(client, "/api/runs/join", new { room.Code, name });
        return client;
    }

    protected static async Task Event(WebSocket socket, string target)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var buffer = new byte[8192];
        while (true)
        {
            var message = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, message.MessageType);
            if (Encoding.UTF8.GetString(buffer, 0, message.Count).Contains($"\"target\":\"{target}\"")) return;
        }
    }

    protected virtual Task<WebSocket> OpenSocket(string ticket, CancellationToken token)
    {
        var ws = Factory.Server.CreateWebSocketClient();
        ws.ConfigureRequest = r => r.Headers.Origin = "https://localhost";
        return ws.ConnectAsync(new Uri($"wss://localhost/hubs/live?access_token={ticket}"), token);
    }

    protected async Task<WebSocket> Connect(HttpClient client, Room room)
    {
        var data = await Post(client, room.Path + "/live-token", new { });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var socket = await OpenSocket(data.GetProperty("accessToken").GetString()!, timeout.Token);
        var handshake = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e");
        await socket.SendAsync(new ArraySegment<byte>(handshake), WebSocketMessageType.Text, true, timeout.Token);
        await Event(socket, "Ready");
        return socket;
    }

    protected static object Answer(JsonElement state, Prompt question, int index = 0) => new
    {
        round = state.GetProperty("revision").GetInt64(),
        input = new { questionId = question.Id, requestId = Guid.NewGuid(), revision = 0,
            answer = new { selected = new[] { question.Options![index].Id } } }
    };
}

public sealed class LiveMediaTests(IntegrationTestWebFactory factory) : LiveApiTest(factory)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedImageStillRequiresTheCurrentQuestionAndAnAuthorizedScreen(bool individual)
    {
        using var host = await Member();
        var image = await Upload(host);
        var question = Question() with { Image = new(image) };
        var second = Question();
        var room = await Lobby(host, (await Document()) with { Questions = [question, second] },
            individual: individual);
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var p = await Connect(player, room);
        using var outsider = await Member();
        var path = $"{room.Path}/live/media/{image}";
        Assert.Equal(NotFound, (await host.GetAsync(path)).StatusCode);
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        var store = Factory.Services.GetRequiredService<TestMediaStore>();
        var before = store.Reads;
        var bytes = await host.GetByteArrayAsync(path);
        Assert.NotEmpty(bytes);
        Assert.Equal(individual ? OK : NotFound, (await player.GetAsync(path)).StatusCode);
        Assert.Equal(NotFound, (await outsider.GetAsync(path)).StatusCode);
        Assert.Equal(bytes, await host.GetByteArrayAsync(path));
        Assert.Equal(before + 1, store.Reads);

        var cachedView = await State(player, room);
        Assert.Equal(NotFound, (await outsider.GetAsync(room.Path + "/live")).StatusCode);
        Factory.Services.GetRequiredService<Infrastructure.Live.LiveContentCache>().Remove(room.Id);
        var restoredView = await State(player, room);
        foreach (var field in restoredView.EnumerateObject().Where(f => f.Name != "serverNow"))
            Assert.Equal(field.Value.GetRawText(), cachedView.GetProperty(field.Name).GetRawText());
        Factory.Services.GetRequiredService<Infrastructure.Live.LiveContentCache>().Remove(room.Id);
        Assert.Equal(individual ? OK : NotFound, (await player.GetAsync(path)).StatusCode);
        await Post(player, room.Path + "/answers", Answer(round, question));
        Assert.Equal(NotFound, (await player.GetAsync(path)).StatusCode);
        Assert.Equal(OK, (await host.GetAsync(path)).StatusCode);
        var review = await State(host, room);
        var board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
        Assert.Equal(NotFound, (await host.GetAsync(path)).StatusCode);
        var next = await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });
        Assert.Equal(NotFound, (await host.GetAsync(path)).StatusCode);
        Assert.Equal(NotFound, (await player.GetAsync(path)).StatusCode);
        await Post(player, room.Path + "/answers", Answer(next, second));
    }

    [Fact]
    public async Task ImageRequestAfterTheDeadlineCannotReuseThePreviousScreen()
    {
        using var host = await Member();
        var image = await Upload(host);
        var question = new Prompt(Guid.NewGuid(), "text", "Capital?", Image: new(image), Accepted: ["Kyiv"]);
        var room = await Lobby(host, (await Document()) with { Questions = [question] });
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var p = await Connect(player, room);
        await Post(host, room.Path + "/start", new { room.Revision });
        var path = $"{room.Path}/live/media/{image}";
        Assert.Equal(OK, (await player.GetAsync(path)).StatusCode);
        var past = DateTime.UtcNow.AddSeconds(-1);
        await DbContext.LiveRooms.Where(r => r.Id == room.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(r => r.Deadline, past).SetProperty(r => r.NextCheck, past));
        Assert.Equal(NotFound, (await player.GetAsync(path)).StatusCode);
        Assert.Equal("finished", (await State(host, room)).GetProperty("phase").GetString());
        Assert.Equal(OK, (await host.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task BlockingRevokesImageAccessWhileCachedAndStorageFailuresCanBeRetried()
    {
        using var host = await Member();
        var image = await Upload(host);
        var question = Question() with { Image = new(image) };
        var room = await Lobby(host, (await Document()) with { Questions = [question] }, individual: true);
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var p = await Connect(player, room);
        var seatId = (await State(host, room)).GetProperty("lobby")[0].GetProperty("id").GetGuid();
        var start = await Post(host, room.Path + "/start", new { room.Revision });
        var path = $"{room.Path}/live/media/{image}";
        var store = Factory.Services.GetRequiredService<TestMediaStore>();
        var before = store.Reads;
        using var file = await player.GetAsync(path);
        var bytes = await file.Content.ReadAsByteArrayAsync();
        var tag = file.Headers.ETag!.ToString();
        Assert.Equal(NotModified, (await ConditionalGet(player, path, tag)).StatusCode);
        await Post(host, room.Path + "/block", new { revision = start.GetProperty("revision"), seatId });
        Assert.Equal(NotFound, (await ConditionalGet(player, path, tag)).StatusCode);
        Assert.Equal(NotFound, (await player.GetAsync(path)).StatusCode);
        Assert.Equal(NotFound, (await player.GetAsync(room.Path + "/live")).StatusCode);
        Assert.Equal(before + 1, store.Reads);

        await Task.Delay(TimeSpan.FromMilliseconds(2100));
        store.BeforeRead = () => throw new IOException("Offline");
        try
        {
            Assert.Equal(NotModified, (await ConditionalGet(host, path, tag)).StatusCode);
            using var failed = await host.GetAsync(path);
            Assert.Equal(ServiceUnavailable, failed.StatusCode);
            Assert.Null(failed.Headers.ETag);
            Assert.True(failed.Headers.CacheControl?.NoStore);
        }
        finally { store.BeforeRead = null; }
        Assert.Equal(bytes, await host.GetByteArrayAsync(path));
        Assert.Equal(before + 3, store.Reads);
        await Post(Client, $"/api/admin/runs/{room.Id}/stop", new { });
    }

}

public partial class LiveTests(IntegrationTestWebFactory factory, ITestOutputHelper output) : LiveApiTest(factory)
{
    [Fact]
    public async Task PartialLiveSettingsKeepDefaultsAndRespectExplicitOverrides()
    {
        using var host = await Member();
        var draft = await Create(host, await Document());
        await Publish(host, draft, "private");
        var path = $"{Root}/{draft.Id}/runs";
        var rules = new { allowGuests = false };
        var solo = (await Post(host, path + "?check=true", new { rules })).GetProperty("rules");
        Assert.False(solo.GetProperty("game").GetBoolean());
        Assert.Equal("finish", solo.GetProperty("reveal").GetString());
        var custom = (await Post(host, path + "?check=true", new
        {
            live = new { }, rules = new { game = false, reveal = "never" }
        })).GetProperty("rules");
        Assert.False(custom.GetProperty("game").GetBoolean());
        Assert.Equal("never", custom.GetProperty("reveal").GetString());
        var live = (await Post(host, path, new { live = new { }, rules })).GetProperty("run").GetProperty("rules");
        Assert.False(live.GetProperty("allowGuests").GetBoolean());
        Assert.True(live.GetProperty("game").GetBoolean());
        Assert.Equal("question", live.GetProperty("reveal").GetString());
    }

    [Fact]
    public async Task LiveAverageIncludesOnlyTimedGradedQuestionsAndSurvivesCleanup()
    {
        using var host = await Member();
        var timed = Question();
        var untimed = Question() with { Seconds = 0 };
        var room = await Lobby(host, (await Document()) with { Questions = [timed, untimed] });
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var connection = await Connect(player, room);
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        await Post(player, room.Path + "/answers", Answer(round, timed));
        var review = await State(host, room);
        var board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
        var next = await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });
        using var late = await Join(room, "Late");
        using var second = await Connect(late, room);
        await Post(player, room.Path + "/answers", Answer(next, untimed));
        await Post(late, room.Path + "/answers", Answer(next, untimed));
        var seat = await DbContext.LiveSeats.AsNoTracking().SingleAsync(s => s.RunId == room.Id && s.Name == "One");
        Assert.Equal(1, seat.TimedCount);
        var past = DateTime.UtcNow.AddDays(-1);
        await DbContext.PlayRuns.Where(r => r.Id == room.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.DetailsUntil, past));
        await DbContext.Attempts.Where(a => a.RunId == room.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.ExpiresAt, past));
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<Infrastructure.Play.PlayMaintenance>().CleanupAsync(default);
        Assert.False(await DbContext.LiveSeats.AnyAsync(s => s.RunId == room.Id));
        var rows = (await Send(host.GetAsync(room.Path + "/leaderboard"))).GetProperty("items").EnumerateArray()
            .ToDictionary(x => x.GetProperty("name").GetString()!, x => x.GetProperty("averageMs"));
        Assert.Equal(seat.TimedMs, rows["One"].GetInt64());
        Assert.Equal(JsonValueKind.Null, rows["Late"].ValueKind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LivePollHonorsSelectionMode(bool singleChoice)
    {
        using var host = await Member();
        var q = Question("poll") with { SingleChoice = singleChoice };
        var room = await Lobby(host, (await Document()) with { Questions = [q] });
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var socket = await Connect(player, room);
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        var question = (await State(player, room)).GetProperty("question");
        Assert.Equal(singleChoice, question.GetProperty("singleChoice").GetBoolean());
        var vote = new
        {
            round = round.GetProperty("revision"),
            input = new { questionId = q.Id, requestId = Guid.NewGuid(), revision = 0,
                answer = new { selected = q.Options!.Select(o => o.Id) } }
        };
        if (singleChoice)
        {
            Assert.Equal(BadRequest, (await player.PostAsJsonAsync(room.Path + "/answers", vote)).StatusCode);
            await Post(player, room.Path + "/answers", Answer(round, q));
        }
        else await Post(player, room.Path + "/answers", vote);
        var distribution = (await State(host, room)).GetProperty("distribution");
        Assert.Equal(1, distribution.GetProperty("total").GetInt32());
        Assert.Equal(singleChoice ? 1 : 2, distribution.GetProperty("counts").EnumerateArray()
            .Sum(item => item.GetProperty("votes").GetInt32()));
    }

    [Fact]
    public async Task Concurrent_players_share_rounds_but_not_private_data()
    {
        using var host = await Member();
        var doc = await Document(2);
        var room = await Lobby(host, doc);
        using var h = await Connect(host, room);
        var clients = await Task.WhenAll(Join(room, "One"), Join(room, "Two"));
        using var one = clients[0];
        using var two = clients[1];
        using var a = await Connect(one, room);
        using var b = await Connect(two, room);
        var monitoring = await Read<Application.Administration.MonitoringReport>(await Client.GetAsync("/api/admin/monitoring"));
        Assert.True(monitoring.SignalRConnections >= 3);
        Assert.True(monitoring.Runtime.OpenLiveTransports >= 3);
        Assert.True(monitoring.Runtime.CachedRooms > 0);
        var cache = Factory.Services.GetRequiredService<Infrastructure.Live.LiveContentCache>();
        var cached = cache.Get(room.Id);
        Assert.NotNull(cached);
        Assert.True(monitoring.LiveGames.Value >= 1);
        Assert.Equal(NotFound, (await Client.GetAsync(room.Path + "/live")).StatusCode);
        Assert.Equal(Forbidden, (await one.PostAsJsonAsync(room.Path + "/start", new { room.Revision })).StatusCode);
        Assert.Equal(2, (await State(host, room)).GetProperty("lobby").GetArrayLength());
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        Assert.Equal(Conflict, (await host.PostAsJsonAsync("/api/auth/me/delete",
            new { confirm = true, proof = new { password = "Editor-Tests-345" } })).StatusCode);
        await Event(b, "Changed");
        var phone = await State(one, room);
        Assert.Equal(JsonValueKind.Null, phone.GetProperty("invitation").ValueKind);
        Assert.Equal(JsonValueKind.Null, phone.GetProperty("question").GetProperty("text").ValueKind);
        Assert.DoesNotContain("\"correct\"", phone.ToString());
        var q = doc.Questions!.Single(p => p.Id == phone.GetProperty("question").GetProperty("id").GetGuid());
        Assert.Same(cached, cache.Get(room.Id));
        cache.Remove(room.Id);
        var answer = Answer(round, q);
        await Post(one, room.Path + "/answers", answer);
        Assert.NotNull(cache.Get(room.Id));
        Assert.NotSame(cached, cache.Get(room.Id));
        await Event(h, "Progress");
        Assert.True((await Post(one, room.Path + "/answers", answer)).GetProperty("replay").GetBoolean());
        await Post(two, room.Path + "/answers", Answer(round, q, 1));
        var review = await State(host, room);
        Assert.Equal("review", review.GetProperty("phase").GetString());
        Assert.Equal(2, review.GetProperty("distribution").GetProperty("total").GetInt32());
        Assert.True((await State(one, room)).GetProperty("personal").GetProperty("correct").GetBoolean());
        Assert.Equal(Conflict, (await host.PostAsJsonAsync(room.Path + "/close-question",
            new { revision = round.GetProperty("revision"), questionId = q.Id, confirm = true })).StatusCode);
        var board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
        Assert.Equal("board", board.GetProperty("phase").GetString());
        round = await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });
        var other = doc.Questions!.Single(p => p.Id != q.Id);
        await Task.WhenAll(clients.Select(c => Post(c, room.Path + "/answers", Answer(round, other))));
        var final = await State(host, room);
        Assert.Equal("finished", final.GetProperty("phase").GetString());
        Assert.Equal("One", final.GetProperty("board")[0].GetProperty("name").GetString());
        Assert.Null(cache.Get(room.Id));
        var revision = final.GetProperty("revision").GetInt64();
        await Task.WhenAll(FinalAndClose(h, room, revision, true), FinalAndClose(a, room, revision),
            FinalAndClose(b, room, revision));
        await ReleasedAsync();
        Assert.Equal(2, await DbContext.Attempts.CountAsync(s => s.RunId == room.Id));
        Assert.Equal(Conflict, (await one.PostAsJsonAsync(room.Path + "/live-token", new { })).StatusCode);
        var id = (await State(one, room)).GetProperty("resultId").GetGuid();
        await Send(one.GetAsync($"/api/attempts/{id}/result"));
        await Send(one.GetAsync(room.Path + "/leaderboard"));
    }

    [Fact]
    public async Task Invitations_moderation_and_admin_stop_respect_membership()
    {
        using var host = await Member();
        var room = await Lobby(host, await Document());
        using var h = await Connect(host, room);
        using var guest = await Join(room, "Guest");
        using var a = await Connect(guest, room);
        var seatId = (await State(host, room)).GetProperty("lobby")[0].GetProperty("id").GetGuid();
        await Post(host, room.Path + "/rotate", new { room.Revision });
        var key = (await State(host, room)).GetProperty("invitation").GetProperty("key").GetGuid();
        Assert.NotEqual(room.Key, key);
        Assert.Equal(NotFound, (await guest.PostAsJsonAsync("/api/runs/join", new { room.Code })).StatusCode);
        Assert.True(await DbContext.ReservedCodes.AnyAsync(c => c.Code == room.Code && c.ReleaseAt > DateTime.UtcNow.AddHours(23)));
        await Post(host, room.Path + "/block", new { room.Revision, seatId });
        Assert.Equal(NotFound, (await guest.PostAsJsonAsync(room.Path + "/live-token", new { })).StatusCode);
        Assert.Equal(Forbidden, (await guest.PostAsJsonAsync("/api/runs/join", new { key })).StatusCode);
        await Post(host, room.Path + "/unblock", new { room.Revision, seatId });
        var rejoined = await Post(guest, "/api/runs/join", new { key });
        Assert.Equal(seatId, rejoined.GetProperty("seatId").GetGuid());
        using var reconnected = await Connect(guest, room);
        await Post(host, room.Path + "/start", new { room.Revision });
        var stop = $"/api/admin/runs/{room.Id}/stop";
        Assert.Equal(Forbidden, (await host.PostAsJsonAsync(stop, new { })).StatusCode);
        await Post(Client, stop, new { });
        var stopped = await State(host, room);
        Assert.Equal("cancelled", stopped.GetProperty("phase").GetString());
        var revision = stopped.GetProperty("revision").GetInt64();
        await Task.WhenAll(FinalAndClose(h, room, revision, true), FinalAndClose(reconnected, room, revision));
        Assert.False(await DbContext.Participants.AnyAsync(p => p.Scope == room.Id));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public async Task Anonymous_votes_never_link_choices_to_players(int count)
    {
        using var host = await Member();
        var q = Question("poll") with { Anonymous = true };
        var room = await Lobby(host, (await Document()) with { Questions = [q] }, new { showStatistics = true });
        using var h = await Connect(host, room);
        var players = await Task.WhenAll(Enumerable.Range(0, count).Select(i => Join(room, "Guest " + i)));
        var sockets = await Task.WhenAll(players.Select(c => Connect(c, room)));
        try
        {
            var state = await Post(host, room.Path + "/start", new { room.Revision });
            await Post(players[0], room.Path + "/answers", Answer(state, q));
            Assert.Equal(JsonValueKind.Null, (await State(host, room)).GetProperty("distribution").ValueKind);
            await Task.WhenAll(players.Skip(1).Select(c => Post(c, room.Path + "/answers", Answer(state, q))));
            var distribution = (await State(host, room)).GetProperty("distribution");
            Assert.Equal(count, distribution.GetProperty("total").GetInt32());
            Assert.Equal(count >= 5, distribution.TryGetProperty("counts", out var counts));
            if (count >= 5) Assert.Equal(count, counts[0].GetProperty("votes").GetInt32());
            var saved = await DbContext.Attempts.Where(a => a.RunId == room.Id).Select(a => a.State).ToListAsync();
            Assert.Equal(count, saved.Count);
            Assert.All(saved, history => Assert.DoesNotContain("selected", history));
        }
        finally
        {
            foreach (var socket in sockets) socket.Dispose();
            foreach (var player in players) player.Dispose();
        }
    }

    private static async Task WaitFor(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!await condition()) await Task.Delay(30, timeout.Token);
    }

    [Fact]
    public async Task Disconnect_pauses_untimed_round_and_timeout_voids_all_votes()
    {
        using var host = await Member();
        var q = Question("poll") with { Seconds = 0, Anonymous = true };
        var room = await Lobby(host, (await Document()) with { Questions = [q, Question()] });
        using var h = await Connect(host, room);
        using var guest = await Join(room, "A");
        using var socket = await Connect(guest, room);
        var state = await Post(host, room.Path + "/start", new { room.Revision });
        h.Abort();
        await WaitFor(() => DbContext.LiveRooms.AnyAsync(r => r.Id == room.Id && r.PausedAt != null));
        Assert.Equal(Conflict, (await guest.PostAsJsonAsync(room.Path + "/answers", Answer(state, q))).StatusCode);
        using var back = await Connect(host, room);
        await Post(guest, room.Path + "/answers", Answer(state, q));
        var polls = (await DbContext.PlayRuns.AsNoTracking().SingleAsync(r => r.Id == room.Id)).Polls;
        Assert.True(await DbContext.Participations.AnyAsync(p => polls.Contains(p.PollId)));
        back.Abort();
        await WaitFor(() => DbContext.LiveRooms.AnyAsync(r => r.Id == room.Id && r.PausedAt != null));
        var expired = DateTime.UtcNow.AddMinutes(-6);
        await DbContext.LiveRooms.Where(r => r.Id == room.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(r => r.PausedAt, expired).SetProperty(r => r.NextCheck, expired));
        Assert.Equal("cancelled", (await State(guest, room)).GetProperty("phase").GetString());
        Assert.False(await DbContext.Participations.AnyAsync(p => polls.Contains(p.PollId)));
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == room.Id));
    }

    [Fact]
    public async Task Cleared_live_draft_keeps_revision_but_is_not_graded()
    {
        using var host = await Member();
        var q = new Prompt(Guid.NewGuid(), "text", "Capital?", Accepted: ["Kyiv"]);
        var room = await Lobby(host, (await Document()) with { Questions = [q] });
        using var h = await Connect(host, room);
        using var guest = await Join(room, "One");
        using var socket = await Connect(guest, room);
        Assert.True((await State(host, room)).GetProperty("host").GetBoolean());
        var round = (await Post(host, room.Path + "/start", new { room.Revision })).GetProperty("revision");
        foreach (var revision in new[] { 0, 1 })
            await Post(guest, room.Path + "/answers", new
            {
                round, input = new { questionId = q.Id, requestId = Guid.NewGuid(), revision,
                    confirm = false, answer = new { text = revision == 0 ? "Kyiv" : null } }
            });
        var player = await State(guest, room);
        Assert.False(player.GetProperty("host").GetBoolean());
        Assert.NotEqual(Guid.Empty, player.GetProperty("seatId").GetGuid());
        Assert.Equal(2, player.GetProperty("saved").GetProperty("revision").GetInt32());
        Assert.Equal(JsonValueKind.Null, player.GetProperty("saved").GetProperty("answer").ValueKind);
        await Post(host, room.Path + "/close-question", new { revision = round, questionId = q.Id, confirm = true });
        Assert.Equal(0, (await State(host, room)).GetProperty("distribution").GetProperty("total").GetInt32());
        Assert.Equal(0, (await State(guest, room)).GetProperty("personal").GetProperty("points").GetInt32());
    }

    [Fact]
    public async Task Timeout_grades_pending_answer_once_and_preserves_visibility()
    {
        using var host = await Member();
        var q = new Prompt(Guid.NewGuid(), "text", "Capital?", Accepted: ["Kyiv"]);
        var room = await Lobby(host, (await Document()) with { Questions = [q] },
            new { reveal = "never", game = true, showBoard = false, showPlace = false, showCounts = false });
        using var h = await Connect(host, room);
        using var guest = await Join(room, "One");
        using var a = await Connect(guest, room);
        var round = (await Post(host, room.Path + "/start", new { room.Revision })).GetProperty("revision");
        await Post(guest, room.Path + "/answers", new
        {
            round, input = new { questionId = q.Id, requestId = Guid.NewGuid(), revision = 0,
                confirm = false, answer = new { text = "Kyiv" } }
        });
        var close = new { revision = round, questionId = q.Id, confirm = true };
        var now = DateTime.UtcNow.AddSeconds(-1);
        await DbContext.LiveRooms.Where(r => r.Id == room.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(r => r.Deadline, now).SetProperty(r => r.NextCheck, now));
        var late = new { round, input = new { questionId = q.Id, requestId = Guid.NewGuid(), revision = 1,
            confirm = true, answer = new { text = "late" } } };
        var responses = await Task.WhenAll(host.PostAsJsonAsync(room.Path + "/close-question", close),
            guest.PostAsJsonAsync(room.Path + "/answers", late));
        Assert.All(responses, response => Assert.Equal(Conflict, response.StatusCode));
        var result = await State(guest, room);
        Assert.Equal("finished", result.GetProperty("phase").GetString());
        Assert.Equal(500, result.GetProperty("personal").GetProperty("points").GetInt32());
        foreach (var field in new[] { "place", "counts", "correct" })
            Assert.Equal(JsonValueKind.Null, result.GetProperty("personal").GetProperty(field).ValueKind);
        Assert.False(result.GetProperty("personal").GetProperty("podium").GetBoolean());
        var detail = await Send(guest.GetAsync($"/api/attempts/{result.GetProperty("resultId").GetGuid()}/result"));
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("place").ValueKind);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("details").ValueKind);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("board").ValueKind);
        Assert.DoesNotContain("Kyiv", (await State(host, room)).ToString());
        Assert.Equal(NotFound, (await guest.GetAsync(room.Path + "/leaderboard")).StatusCode);
        Assert.Equal(1, await DbContext.Attempts.CountAsync(s => s.RunId == room.Id));
    }


    [Theory, Trait("Category", "Load")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Five_rooms_of_fifty_players(bool cleanup, bool personalLimits)
    {
        // Separate browsers sharing one school network, directly and through a trusted reverse proxy.
        var hosts = new List<HttpClient>();
        var rooms = new List<Room>();
        var questions = new List<Prompt>();
        var sockets = new System.Collections.Concurrent.ConcurrentBag<WebSocket>();
        var phones = new WebSocket[250];
        var players = new List<HttpClient>();
        var elapsed = new double[250];
        var watch = Stopwatch.StartNew();
        void Measure(string name) => output.WriteLine($"cleanup={cleanup} limits={personalLimits} {name} p95 {elapsed.Order().ElementAt(237):F0} ms");
        int RoomIndex(int i) => personalLimits && i == 245 ? 1 : i % 5;
        HttpClient SchoolBrowser() => !cleanup ? NetworkClient("192.0.2.25") :
            NetworkClient("192.0.2.253", personalLimits ? "198.51.100.12" : "198.51.100.11");

        using var editor = await Member(SchoolBrowser());
        var document = await Document(12);
        var draft = await Create(editor, document);
        var saves = new List<double>();
        async Task SaveDrafts()
        {
            for (var n = 0; n < 20; n++)
            {
                var changed = document with { Title = $"Autosave {draft.Id} {n}" };
                var start = watch.Elapsed;
                draft = await Read<DraftResult>(await Save(editor, draft, changed));
                saves.Add((watch.Elapsed - start).TotalMilliseconds);
                Assert.Equal(changed.Title, draft.Document.Title);
            }
        }

        async Task<CleanupResult> Clean()
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AdaptiveCleanup>().RunAsync(default);
        }
        try
        {
            for (var i = 0; i < 5; ++i)
            {
                var host = await Member(SchoolBrowser());
                hosts.Add(host);
                if (personalLimits && i < 2)
                {
                    var id = (await Send(host.GetAsync("/api/auth/me"))).GetProperty("id").GetGuid();
                    (await Client.PutAsJsonAsync($"/api/admin/users/{id}/limits",
                        new { playerLimit = i == 0 ? 49 : 51 })).EnsureSuccessStatusCode();
                }
                var doc = await Document();
                questions.Add(doc.Questions!.Single());
                // Fixed points let this test detect missing or duplicate scores, independent of latency.
                rooms.Add(await Lobby(host, doc, new { game = false }));
                sockets.Add(await Connect(host, rooms[i]));
            }
            for (var i = 0; i < 250; ++i) players.Add(SchoolBrowser());
            await Task.WhenAll(players.Select(RefreshCsrfAsync));
            async Task ParallelClients(Func<int, Task> action)
            {
                await Task.WhenAll(Enumerable.Range(0, players.Count).Select(async i =>
                {
                    var start = watch.Elapsed;
                    await action(i);
                    elapsed[i] = (watch.Elapsed - start).TotalMilliseconds;
                }));
            }
            await ParallelClients(i => Post(players[i], "/api/runs/join", new { rooms[RoomIndex(i)].Code, name = "P" + i }));
            Measure("join");
            using var extra = Guest();
            await RefreshCsrfAsync(extra);
            Assert.Equal(Conflict, (await extra.PostAsJsonAsync("/api/runs/join", new { rooms[0].Code })).StatusCode);
            await ParallelClients(async i =>
            {
                phones[i] = await Connect(players[i], rooms[RoomIndex(i)]);
                sockets.Add(phones[i]);
            });
            Measure("connect");
            var rounds = await Task.WhenAll(rooms.Select((r, i) => Post(hosts[i], r.Path + "/start", new { r.Revision })));
            await ParallelClients(async i =>
            {
                await Event(phones[i], "Changed");
                var current = await State(players[i], rooms[RoomIndex(i)]);
                Assert.Equal(questions[RoomIndex(i)].Id, current.GetProperty("question").GetProperty("id").GetGuid());
            });
            Measure("question");
            var ids = rooms.Select(r => r.Id).ToArray();
            if (cleanup)
            {
                await DbContext.Database.ExecuteSqlRawAsync("""
                    INSERT INTO reserved_codes(code, release_at)
                    SELECT lpad(n::text, 6, '0'), now() - interval '1 day' FROM generate_series(1, 37) AS n
                    ON CONFLICT DO NOTHING
                    """);
            }
            if (Environment.GetEnvironmentVariable("QUIZ_LAST_SECOND") == "1")
            {
                var end = DateTime.UtcNow.AddSeconds(1);
                await DbContext.LiveRooms.Where(r => ids.Contains(r.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Deadline, end).SetProperty(r => r.NextCheck, end));
            }
            using var sql = new LiveLoadTests.Commands(Factory.Services.GetRequiredService<IHttpContextAccessor>(), ids);
            var cleanupRun = cleanup ? Clean() : null;
            var editing = SaveDrafts();
            var submissions = ParallelClients(i => Post(players[i], rooms[RoomIndex(i)].Path + "/answers",
                Answer(rounds[RoomIndex(i)], questions[RoomIndex(i)])));
            var sessions = await DbContext.Database.SqlQueryRaw<int>(
                """SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE datname = current_database()""")
                .SingleAsync();
            await Task.WhenAll(submissions, editing);
            if (cleanupRun != null)
            {
                var pass = await cleanupRun;
                Assert.Equal(CleanupMode.Live, pass.Mode);
                Assert.Equal(8, pass.Processed);
                Assert.True(pass.Deferred);
            }
            Measure("answer");
            var opens = sql.OpenTimes;
            // One transaction per group of waiting players, with either a combined read or
            // separate metadata, seats and counts. Finalization loads the remaining seats.
            var minimum = Enumerable.Range(0, players.Count).GroupBy(RoomIndex)
                .Sum(g => (g.Count() + LiveSignal.MaxBatchSize - 1) / LiveSignal.MaxBatchSize);
            Assert.InRange(opens.Length, minimum, players.Count - 1);
            Assert.InRange(sql.AnswerCount, 3L * opens.Length, 5L * opens.Length + 10 * rooms.Count);
            Assert.True(sql.AnswerCount < 3L * players.Count);
            output.WriteLine($"PEAK sql={sql.AnswerCount} opens={opens.Length} " +
                $"openP95={opens[(int)Math.Ceiling(opens.Length * 0.95) - 1]:F2}ms " +
                $"answerP50={elapsed.Order().ElementAt(124):F1}ms answerMax={elapsed.Max():F1}ms");
            output.WriteLine($"cleanup={cleanup} limits={personalLimits} save p95 {saves.Order().ElementAt(18):F0} ms, process {Environment.WorkingSet / 1048576} MiB, db connections {sessions}");
            var saved = await Read<DraftResult>(await editor.GetAsync($"{Root}/{draft.Id}/draft"));
            Assert.Equal(draft.Revision, saved.Revision);
            Assert.Equal(draft.Document.Title, saved.Document.Title);
            Assert.Equal(250, await DbContext.Attempts.CountAsync(a => ids.Contains(a.RunId) && a.Points == 1000));
            await ParallelClients(async i =>
            {
                await Event(phones[i], "Changed");
                var final = await State(players[i], rooms[RoomIndex(i)]);
                Assert.Equal("finished", final.GetProperty("phase").GetString());
                Assert.Equal(3, final.GetProperty("board").GetArrayLength());
            });
            Measure("podium");
            if (cleanup)
            {
                Assert.False((await Clean()).Deferred);
                Assert.False(await DbContext.ReservedCodes.AnyAsync(c => c.ReleaseAt <= DateTime.UtcNow));
            }
        }
        finally
        {
            foreach (var socket in sockets) socket.Dispose();
            foreach (var client in players.Concat(hosts)) client.Dispose();
        }
    }

    [Fact]
    public async Task Only_one_lobby_is_allocated_and_only_trusted_websocket_origins_are_accepted()
    {
        using var host = await Member();
        var draft = await Create(host, await Document());
        await Publish(host, draft, "private");
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            host.PostAsJsonAsync($"{Root}/{draft.Id}/runs", new { live = new { } })));
        Assert.Single(responses, r => r.StatusCode == Conflict);
        var run = (await Read<JsonElement>(responses.Single(r => r.IsSuccessStatusCode))).GetProperty("run");
        Assert.True(run.GetProperty("rules").GetProperty("game").GetBoolean());
        var room = run.Deserialize<Room>(JsonSerializerOptions.Web)!;
        var data = await Post(host, room.Path + "/live-token", new { });
        var token = data.GetProperty("accessToken").GetString();
        using var api = Guest();
        api.DefaultRequestHeaders.Add("Origin", "https://unknown.invalid");
        api.DefaultRequestHeaders.Authorization = new("Bearer", token);
        const string negotiate = "/hubs/live/negotiate?negotiateVersion=1";
        Assert.Equal(Forbidden, (await api.PostAsync(negotiate, null)).StatusCode);
        api.DefaultRequestHeaders.Remove("Origin");
        api.DefaultRequestHeaders.Add("Origin", "https://localhost");
        Assert.Equal(OK, (await api.PostAsync(negotiate, null)).StatusCode);
        api.DefaultRequestHeaders.Authorization = new("Bearer", "invalid");
        Assert.Equal(Unauthorized, (await api.PostAsync(negotiate, null)).StatusCode);
        Assert.Contains(room.Id.ToString(), (await Send(Client.GetAsync("/api/admin/live-games"))).ToString());
        var left = DateTime.UtcNow.AddMinutes(-3);
        await DbContext.LiveRooms.Where(r => r.Id == room.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(r => r.HostLeft, left).SetProperty(r => r.NextCheck, left.AddMinutes(2)));
        Assert.Equal("lobby-expired", (await State(host, room)).GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Reconnect_does_not_duplicate_seats_or_extend_the_shared_deadline()
    {
        using var host = await Member();
        var doc = await Document();
        var room = await Lobby(host, doc);
        using var h = await Connect(host, room);
        using var one = await Join(room, "One");
        using var a = await Connect(one, room);
        var state = await Post(host, room.Path + "/start", new { room.Revision });
        var deadline = (await State(one, room)).GetProperty("deadline").GetDateTime();
        using var two = await Join(room, "Two");
        using var b = await Connect(two, room);
        await Post(host, room.Path + "/late-join", new { revision = state.GetProperty("revision"), enabled = false });
        using var other = Guest();
        await RefreshCsrfAsync(other);
        Assert.Equal(Conflict, (await other.PostAsJsonAsync("/api/runs/join", new { room.Code })).StatusCode);
        b.Abort();
        await WaitFor(() => DbContext.LiveSeats.AnyAsync(s => s.RunId == room.Id && s.LeftAt != null));
        await Post(one, room.Path + "/answers", Answer(state, doc.Questions![0]));
        Assert.Equal("question", (await State(host, room)).GetProperty("phase").GetString());
        using var reconnect = await Connect(two, room);
        var online = await Send(Client.GetAsync("/api/admin/analytics/online"));
        Assert.True(online.GetProperty("players").GetInt32() >= 2);
        Assert.Equal(deadline, (await State(two, room)).GetProperty("deadline").GetDateTime());
        Assert.Equal(2, await DbContext.LiveSeats.CountAsync(s => s.RunId == room.Id));
        await Post(two, room.Path + "/answers", Answer(state, doc.Questions![0]));
        Assert.Equal("finished", (await State(host, room)).GetProperty("phase").GetString());
        var summary = await DbContext.PlayRuns.AsNoTracking().SingleAsync(r => r.Id == room.Id);
        Assert.Equal(1, summary.Reconnects);
        Assert.Equal(2, summary.PeakPlayers);
        Assert.Equal(2, summary.Audience);
        Assert.False(summary.Cancelled);
        var report = await Send(Client.GetAsync("/api/admin/analytics?period=today"));
        var stats = report.GetProperty("current").GetProperty("metrics");
        Assert.True(stats.GetProperty("liveGames").GetInt64() > 0);
        Assert.True(stats.GetProperty("reconnects").GetInt64() > 0);
        Assert.NotEmpty(report.GetProperty("peakHours").EnumerateArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Losing_host_account_before_start_releases_the_slot(bool delete)
    {
        using var host = await Member();
        var id = (await Send(host.GetAsync("/api/auth/me"))).GetProperty("id").GetGuid();
        var room = await Lobby(host, await Document());
        using var h = await Connect(host, room);
        using var guest = await Join(room, "Player");
        if (delete) (await Client.DeleteAsync($"/api/admin/users/{id}")).EnsureSuccessStatusCode();
        else (await Client.PostAsJsonAsync($"/api/admin/users/{id}/block",
            new { reason = "Blocked", days = 1, includeQuizzes = false })).EnsureSuccessStatusCode();
        await WaitFor(() => DbContext.LiveRooms.AnyAsync(r => r.Id == room.Id && r.Phase == Phase.Cancelled));
        Assert.Equal(NotFound, (await guest.PostAsJsonAsync("/api/runs/join", new { room.Key })).StatusCode);
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == room.Id));
    }

    [Fact]
    public async Task Blocked_host_can_reconnect_only_to_finish_the_current_game()
    {
        using var host = await Member();
        var id = (await Send(host.GetAsync("/api/auth/me"))).GetProperty("id").GetGuid();
        var doc = await Document(2);
        var room = await Lobby(host, doc);
        using var h = await Connect(host, room);
        using var guest = await Join(room, "Player");
        using var socket = await Connect(guest, room);
        var start = await Post(host, room.Path + "/start", new { room.Revision });
        Assert.Equal(Conflict, (await Client.DeleteAsync($"/api/admin/users/{id}")).StatusCode);
        (await Client.PostAsJsonAsync($"/api/admin/users/{id}/block",
            new { reason = "Blocked", days = 1, includeQuizzes = true })).EnsureSuccessStatusCode();
        await RefreshCsrfAsync(host);
        Assert.Equal(Unauthorized, (await host.GetAsync("/api/auth/me")).StatusCode);
        h.Abort();
        await WaitFor(() => DbContext.LiveRooms.AnyAsync(r => r.Id == room.Id && r.HostLeft != null));
        var review = await Post(guest, room.Path + "/answers", Answer(start, doc.Questions![0]));
        Assert.Equal(JsonValueKind.String, (await State(guest, room)).GetProperty("pausedAt").ValueKind);
        using var back = await Connect(host, room);
        Assert.Equal(1, await DbContext.PlayRuns.Where(r => r.Id == room.Id).Select(r => r.HostLosses).SingleAsync());
        var board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
        var round = await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });
        var answer = Answer(round, doc.Questions[1]);
        await Post(guest, room.Path + "/answers", answer);
        Assert.True((await Post(guest, room.Path + "/answers", answer)).GetProperty("replay").GetBoolean());
        Assert.Equal(NotFound, (await host.GetAsync(room.Path + "/live")).StatusCode);
        Assert.Equal(1, await DbContext.Attempts.CountAsync(s => s.RunId == room.Id));
    }

    [Fact]
    public async Task Worker_finishes_timed_question_without_any_client_polling()
    {
        using var host = await Member();
        var room = await Lobby(host, (await Document()) with { Defaults = new(Seconds: 1) });
        using var h = await Connect(host, room);
        using var guest = await Join(room, "Player");
        using var socket = await Connect(guest, room);
        await Post(host, room.Path + "/start", new { room.Revision });
        await WaitFor(() => DbContext.LiveRooms.AnyAsync(r => r.Id == room.Id && r.Phase == Phase.Finished));
        var state = await State(host, room);
        Assert.Equal(0, state.GetProperty("distribution").GetProperty("total").GetInt32());
        var participant = await DbContext.Participants.SingleAsync(p => p.Scope == room.Id);
        Assert.Equal(0, participant.Points);
        Assert.Equal(0, participant.LiveWrong);
    }
}
