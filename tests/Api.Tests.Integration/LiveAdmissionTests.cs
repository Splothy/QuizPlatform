using System.Net.Http.Json;
using Api.Modules;
using Application.Quizzes.Editor;
using Application.Quizzes.Live;
using Domain.Quizzes.Editor;
using Infrastructure.Live;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class LiveAdmissionTests(IntegrationTestWebFactory factory) : LiveApiTest(factory)
{
    [Fact]
    public async Task Reconnect_keeps_each_draft_and_the_other_players_grace_period()
    {
        using var host = await Member();
        var q = new Prompt(Guid.NewGuid(), "text", "Capital?", Accepted: ["Kyiv"]);
        var room = await Lobby(host, (await Document()) with { Questions = [q] });
        using var screen = await Connect(host, room);
        using var first = await Join(room, "First");
        using var second = await Join(room, "Second");
        using var a = await Connect(first, room);
        using var b = await Connect(second, room);
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        var request = Guid.NewGuid();
        await Post(first, room.Path + "/answers", new
        {
            round = round.GetProperty("revision"),
            input = new { questionId = q.Id, requestId = request, revision = 0,
                confirm = false, answer = new { text = "Kyiv" } }
        });
        var rooms = DbContext.LiveRooms.AsNoTracking().Where(r => r.Id == room.Id);
        var deadline = (await rooms.SingleAsync()).Deadline;
        b.Abort();
        var seats = DbContext.LiveSeats.AsNoTracking().Where(s => s.RunId == room.Id);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!await seats.AnyAsync(s => s.LeftAt != null, timeout.Token))
            await Task.Delay(10, timeout.Token);
        var grace = (await seats.SingleAsync(s => s.Name == "Second")).LeftAt!.Value.AddSeconds(10);
        using var replacement = await Connect(first, room);
        Assert.Equal(grace, (await rooms.SingleAsync()).NextCheck);
        var saved = (await State(first, room)).GetProperty("saved");
        Assert.Equal(request, saved.GetProperty("requestId").GetGuid());
        Assert.Equal("Kyiv", saved.GetProperty("answer").GetProperty("text").GetString());
        using var back = await Connect(second, room);
        var current = await rooms.SingleAsync();
        Assert.Equal(deadline, current.Deadline);
        Assert.Equal(deadline, current.NextCheck);
        Assert.Equal(2, await seats.CountAsync());
    }

    [Fact]
    public async Task Concurrent_admission_reserves_one_seat_per_player_and_respects_capacity()
    {
        using var host = await Member();
        var room = await Lobby(host, await Document());
        using var screen = await Connect(host, room);
        using var bad = Guest();
        await RefreshCsrfAsync(bad);
        Assert.Equal(BadRequest, (await bad.PostAsJsonAsync("/api/runs/join",
            new { room.Code, name = "Invalid\0name" })).StatusCode);
        await DbContext.LiveRooms.Where(r => r.Id == room.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Capacity, 4));
        using var first = await Join(room, "First");
        using var socket = await Connect(first, room);
        var guests = Enumerable.Range(0, 10).Select(_ => Guest()).ToArray();
        try
        {
            await Task.WhenAll(guests.Select(RefreshCsrfAsync));
            var tasks = guests.Select((guest, i) => guest.PostAsJsonAsync("/api/runs/join",
                new { room.Code, name = "Guest " + i })).ToArray();
            var repeat = Post(first, "/api/runs/join", new { room.Key, name = "Updated" });
            var responses = await Task.WhenAll(tasks);
            Assert.Equal(3, responses.Count(r => r.StatusCode == OK));
            Assert.Equal(7, responses.Count(r => r.StatusCode == Conflict));
            var id = (await repeat).GetProperty("seatId").GetGuid();
            var seats = await DbContext.LiveSeats.AsNoTracking().Where(s => s.RunId == room.Id).ToArrayAsync();
            Assert.Equal(4, seats.Length);
            Assert.Equal("Updated", seats.Single(s => s.Id == id).Name);
            Assert.Equal(1, seats.Count(s => s.Connection != null));
            var lobby = await DbContext.LiveRooms.AsNoTracking().SingleAsync(r => r.Id == room.Id);
            Assert.Null(lobby.EmptySince);
            Assert.Equal(seats.Min(s => s.LeftAt)!.Value.AddSeconds(10), lobby.NextCheck);
        }
        finally
        {
            foreach (var guest in guests) guest.Dispose();
        }
    }

    [Fact]
    public async Task A_transport_group_checks_each_session_device_and_stale_disconnect_separately()
    {
        using var host = await Member();
        var room = await Lobby(host, await Document());
        using var screen = await Connect(host, room);
        using var first = await Member();
        using var second = await Member();
        async Task<LiveIdentity> Identity(HttpClient client)
        {
            await Post(client, "/api/runs/join", new { room.Code });
            var ticket = await Post(client, room.Path + "/live-token", new { });
            return Factory.Services.GetRequiredService<LiveTickets>().Read(ticket.GetProperty("accessToken").GetString())!;
        }
        var a = await Identity(first);
        var b = await Identity(second);
        async Task Change(LiveIdentity who, string connection, bool leave = false)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var game = scope.ServiceProvider.GetRequiredService<LiveGame>();
            if (leave) await game.LeaveAsync(who, connection, default);
            else await game.ConnectAsync(who, connection, default);
        }

        var signal = Factory.Services.GetRequiredService<LiveSignal>();
        Task initial, other, invalid, wrongDevice, replacement, stale;
        using (await signal.EnterAsync(room.Id, default))
        {
            initial = Change(a, "old");
            other = Change(b, "second");
            invalid = Change(a with { SessionId = b.SessionId }, "invalid");
            wrongDevice = Change(b with { Device = a.Device }, "wrong");
            replacement = Change(a, "new");
            stale = Change(a, "old", leave: true);
        }
        await Task.WhenAll(initial, other, replacement, stale);
        Assert.Equal(404, (await Assert.ThrowsAsync<EditorException>(() => invalid)).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<EditorException>(() => wrongDevice)).Status);
        var seats = await DbContext.LiveSeats.AsNoTracking().Where(s => s.RunId == room.Id).ToArrayAsync();
        Assert.Equal("new", seats.Single(s => s.PlayerId == a.PlayerId).Connection);
        Assert.Equal("second", seats.Single(s => s.PlayerId == b.PlayerId).Connection);
        Assert.All(seats, s => Assert.Null(s.LeftAt));
        Assert.Equal(1, await DbContext.PlayRuns.Where(r => r.Id == room.Id).Select(r => r.Reconnects).SingleAsync());
    }
}
