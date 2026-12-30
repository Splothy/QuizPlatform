using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Live;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public partial class LiveTests
{
    private HttpClient NetworkClient(string peer, string? forwarded = null)
    {
        var handler = new CookieContainerHandler
        {
            InnerHandler = Factory.Server.CreateHandler(ctx => ctx.Connection.RemoteIpAddress = IPAddress.Parse(peer))
        };
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        if (forwarded != null) http.DefaultRequestHeaders.Add("X-Forwarded-For", forwarded);
        return http;
    }

    [Fact]
    public async Task JoinHasNetworkAndBrowserLimitsAndTrustsOnlyTheConfiguredProxy()
    {
        const string path = "/api/runs/join";
        using var device = NetworkClient("192.0.2.77");
        await RefreshCsrfAsync(device);
        var missing = new { key = Guid.NewGuid() };
        // First visit receives the signed device cookie. Subsequent requests share its minute budget.
        Assert.Equal(NotFound, (await device.PostAsJsonAsync(path, missing)).StatusCode);
        for (var i = 0; i < 60; i++)
            Assert.Equal(NotFound, (await device.PostAsJsonAsync(path, missing)).StatusCode);
        Assert.Equal(TooManyRequests, (await device.PostAsJsonAsync(path, missing)).StatusCode);

        const string school = "198.51.100.80";
        using var shared = NetworkClient(school);
        // Missing antiforgery token. The network budget is consumed before any game can be joined.
        await Parallel.ForEachAsync(Enumerable.Range(0, 600), new ParallelOptions { MaxDegreeOfParallelism = 12 },
            async (_, ct) => Assert.Equal(BadRequest, (await shared.PostAsJsonAsync(path, missing, ct)).StatusCode));
        using var same = NetworkClient(school, "198.51.100.81");
        Assert.Equal(TooManyRequests, (await same.PostAsJsonAsync(path, missing)).StatusCode);
        using var proxy = NetworkClient("192.0.2.253", "198.51.100.82, " + school);
        Assert.Equal(TooManyRequests, (await proxy.PostAsJsonAsync(path, missing)).StatusCode);
        using var another = NetworkClient("192.0.2.253", "198.51.100.81");
        await RefreshCsrfAsync(another);
        Assert.Equal(NotFound, (await another.PostAsJsonAsync(path, missing)).StatusCode);
    }

    private static async Task<JsonElement> LobbyUpdate(WebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var buffer = new byte[8192];
        while (true)
        {
            var message = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, message.MessageType);
            foreach (var part in Encoding.UTF8.GetString(buffer, 0, message.Count).Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
            {
                var frame = JsonSerializer.Deserialize<JsonElement>(part);
                if (!frame.TryGetProperty("target", out var target)) continue;
                Assert.Equal("Lobby", target.GetString());
                return frame.GetProperty("arguments")[0];
            }
        }
    }

    [Fact]
    public async Task LobbySendsOnlyPublicChangesAndReleasesDisconnectedSeats()
    {
        using var host = await Member();
        var room = await Lobby(host, await Document());
        await DbContext.LiveRooms.Where(r => r.Id == room.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Capacity, 1));
        using var h = await Connect(host, room);
        using var player = await Join(room, "Guest");
        var delta = await LobbyUpdate(h);
        var seat = Assert.Single(delta.GetProperty("updated").EnumerateArray());
        Assert.Equal("Guest", seat.GetProperty("name").GetString());
        Assert.Equal(3, seat.EnumerateObject().Count());
        var id = seat.GetProperty("id").GetGuid();
        using var initial = await Connect(player, room);
        initial.Abort();
        await WaitFor(() => DbContext.LiveSeats.AnyAsync(s => s.Id == id && s.LeftAt != null));
        using var back = await Connect(player, room);
        Assert.Equal(id, (await State(host, room)).GetProperty("lobby")[0].GetProperty("id").GetGuid());
        back.Abort();
        await WaitFor(() => DbContext.LiveSeats.AnyAsync(s => s.Id == id && s.LeftAt != null));
        using var next = Guest();
        await RefreshCsrfAsync(next);
        Assert.Equal(Conflict, (await next.PostAsJsonAsync("/api/runs/join", new { room.Code })).StatusCode);
        var left = DateTime.UtcNow.AddSeconds(-11);
        await DbContext.LiveSeats.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.LeftAt, left));
        await DbContext.LiveRooms.Where(r => r.Id == room.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.NextCheck, left));
        Assert.Empty((await State(host, room)).GetProperty("lobby").EnumerateArray());
        Assert.Equal(id, (await LobbyUpdate(h)).GetProperty("removed")[0].GetGuid());
        Assert.Equal(NotFound, (await player.PostAsJsonAsync(room.Path + "/live-token", new { })).StatusCode);
        await Post(next, "/api/runs/join", new { room.Code });
        Assert.Equal(1, await DbContext.LiveSeats.CountAsync(s => s.RunId == room.Id));
        await Post(Client, $"/api/admin/runs/{room.Id}/stop", new { });
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnswerOrderFollowsScreenAndSurvivesConnectionReplacement(bool individual, bool shuffle)
    {
        using var host = await Member();
        var choices = Enumerable.Range(0, 6).Select(i => new Choice(Guid.NewGuid(), $"Option {i}", Correct: i == 0)).ToArray();
        var question = Question() with { Options = choices };
        var doc = (await Document()) with { Questions = [question], Defaults = new(Seconds: 30, ShuffleAnswers: shuffle) };
        var room = await Lobby(host, doc, individual: individual);
        using var h = await Connect(host, room);
        var users = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => Join(room, "Player " + i)));
        var sockets = await Task.WhenAll(users.Select(p => Connect(p, room)));
        static Guid[] Order(JsonElement state) => state.GetProperty("question").GetProperty("options")
            .EnumerateArray().Select(o => o.GetProperty("id").GetGuid()).ToArray();
        try
        {
            var round = await Post(host, room.Path + "/start", new { room.Revision });
            var common = Order(await State(host, room));
            var phones = await Task.WhenAll(users.Select(p => State(p, room)));
            foreach (var phone in phones)
            {
                Assert.Equal(common.Order(), Order(phone).Order());
                Assert.Equal(individual, phone.GetProperty("question").GetProperty("text").ValueKind == JsonValueKind.String);
                if (!individual || !shuffle) Assert.Equal(common, Order(phone));
            }
            if (individual && shuffle)
                Assert.Contains(phones, phone => !Order(phone).SequenceEqual(Order(phones[0])));
            using var replacement = await Connect(users[0], room);
            Assert.Equal(Order(phones[0]), Order(await State(users[0], room)));
            await Task.WhenAll(users.Select(p => Post(p, room.Path + "/answers", Answer(round, question))));
            Assert.Equal(5, await DbContext.Attempts.CountAsync(a => a.RunId == room.Id && a.Correct == 1));
        }
        finally
        {
            foreach (var socket in sockets) socket.Dispose();
            foreach (var user in users) user.Dispose();
        }
    }

    [Fact]
    public async Task MaintenanceAllowsExistingPlayersToReconnectAndFinishButClosesAdmission()
    {
        using var host = await Member();
        var doc = await Document();
        var room = await Lobby(host, doc);
        using var h = await Connect(host, room);
        using var player = await Join(room, "Guest");
        using var socket = await Connect(player, room);
        using var outsider = Guest();
        await RefreshCsrfAsync(outsider);
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        await DbContext.PlatformSettings.ExecuteUpdateAsync(s => s.SetProperty(p => p.Maintenance, true));
        try
        {
            Assert.Equal(ServiceUnavailable, (await outsider.PostAsJsonAsync("/api/runs/join", new { room.Code })).StatusCode);
            Assert.Equal(ServiceUnavailable, (await host.GetAsync("/quizzes")).StatusCode);
            Assert.Equal(NotFound, (await outsider.GetAsync(room.Path + "/live")).StatusCode);
            using var resumed = await Connect(player, room);
            using var presenter = await Connect(host, room);
            await Post(player, room.Path + "/answers", Answer(round, doc.Questions![0]));
            Assert.Equal("finished", (await State(host, room)).GetProperty("phase").GetString());
            Assert.NotEqual(JsonValueKind.Null, (await State(player, room)).GetProperty("resultId").ValueKind);
        }
        finally
        {
            await DbContext.PlatformSettings.ExecuteUpdateAsync(s => s.SetProperty(p => p.Maintenance, false));
        }
    }

    [Fact]
    public async Task A_draft_alone_waits_for_manual_close_on_an_untimed_question()
    {
        using var host = await Member();
        var q = new Prompt(Guid.NewGuid(), "text", "Capital?", Accepted: ["Kyiv"], Seconds: 0);
        var room = await Lobby(host, (await Document()) with { Questions = [q] });
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var socket = await Connect(player, room);
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        await Post(player, room.Path + "/answers", new
        {
            round = round.GetProperty("revision"),
            input = new { questionId = q.Id, requestId = Guid.NewGuid(), revision = 0,
                confirm = false, answer = new { text = "Kyiv" } }
        });
        socket.Abort();
        await WaitFor(() => DbContext.LiveSeats.AnyAsync(s => s.RunId == room.Id && s.LeftAt != null));
        Assert.Equal("question", (await State(host, room)).GetProperty("phase").GetString());
        var left = DateTime.UtcNow.AddSeconds(-11);
        await DbContext.LiveSeats.Where(s => s.RunId == room.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.LeftAt, left));
        await DbContext.LiveRooms.Where(r => r.Id == room.Id).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.StartedAt, left.AddSeconds(-2)).SetProperty(r => r.OpenedAt, left.AddSeconds(-2))
            .SetProperty(r => r.NextCheck, left.AddSeconds(10)));
        Assert.Equal("question", (await State(host, room)).GetProperty("phase").GetString());
        Assert.Equal("Kyiv", (await State(player, room)).GetProperty("saved")
            .GetProperty("answer").GetProperty("text").GetString());
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == room.Id));
        await Post(host, room.Path + "/close-question", new
        {
            revision = round.GetProperty("revision"), questionId = q.Id, confirm = true
        });
        Assert.Equal("finished", (await State(host, room)).GetProperty("phase").GetString());
        Assert.Equal(1, await DbContext.Attempts.CountAsync(a => a.RunId == room.Id && a.Correct == 1));
    }

    [Fact]
    public async Task ParallelStartCloseAndNextApplyEachTransitionOnce()
    {
        using var host = await Member();
        var doc = await Document(2);
        var room = await Lobby(host, doc);
        using var h = await Connect(host, room);
        using var player = await Join(room, "Guest");
        using var socket = await Connect(player, room);
        async Task<JsonElement> Once(string action, object input)
        {
            var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => host.PostAsJsonAsync(room.Path + action, input)));
            Assert.Single(responses, r => r.StatusCode == Conflict);
            return await Read<JsonElement>(Assert.Single(responses, r => r.StatusCode == OK));
        }
        var first = await Once("/start", new { room.Revision });
        var review = await Once("/close-question", new { revision = first.GetProperty("revision"), questionId = doc.Questions![0].Id, confirm = true });
        var board = await Once("/next", new { revision = review.GetProperty("revision") });
        Assert.Equal("board", board.GetProperty("phase").GetString());
        var second = await Once("/next", new { revision = board.GetProperty("revision") });
        var answer = Answer(second, doc.Questions[1]);
        var saved = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Post(player, room.Path + "/answers", answer)));
        Assert.Single(saved, x => x.TryGetProperty("replay", out _));
        Assert.Equal(1, await DbContext.Attempts.CountAsync(a => a.RunId == room.Id && a.Correct == 1));
    }
}
