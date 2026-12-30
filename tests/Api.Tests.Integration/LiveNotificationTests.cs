using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Api.Modules;
using Infrastructure.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using Xunit.Abstractions;

namespace Api.Tests.Integration;

public abstract partial class LiveApiTest
{
    // SignalR can combine multiple JSON records into one WebSocket message.
    protected static async IAsyncEnumerable<JsonElement> Messages(WebSocket socket)
    {
        var bytes = new byte[8192];
        using var buffer = new MemoryStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            var frame = await socket.ReceiveAsync(new ArraySegment<byte>(bytes), timeout.Token);
            if (frame.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
                yield break;
            }
            buffer.Write(bytes, 0, frame.Count);
            if (!frame.EndOfMessage) continue;
            foreach (var json in Encoding.UTF8.GetString(buffer.ToArray()).Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
            {
                var message = JsonSerializer.Deserialize<JsonElement>(json);
                if (message.GetProperty("type").GetInt32() == 1) yield return message;
            }
            buffer.SetLength(0);
        }
    }

    protected static async Task FinalAndClose(WebSocket socket, Room room, long revision, bool host = false)
    {
        var final = false;
        await foreach (var message in Messages(socket))
        {
            Assert.False(final, "Received another event after the final Changed.");
            var target = message.GetProperty("target").GetString();
            if (!host) Assert.NotEqual("Progress", target);
            var data = message.GetProperty("arguments")[0];
            Assert.Equal(room.Id, data.GetProperty("runId").GetGuid());
            if (target == "Changed" && data.GetProperty("revision").GetInt64() == revision) final = true;
        }
        Assert.True(final, "Socket closed before the final Changed.");
    }

    protected async Task ReleasedAsync()
    {
        var bus = Factory.Services.GetRequiredService<LiveBus>();
        var runtime = Factory.Services.GetRequiredService<RuntimeSampler>();
        for (var i = 0; i < 100 && runtime.Read().OpenLiveTransports != 0; i++) await Task.Delay(30);
        Assert.Equal(0, bus.ConnectionCount);
        Assert.Equal(0, runtime.Read().OpenLiveTransports);
    }
}

public sealed class LiveNotificationTests(IntegrationTestWebFactory factory, ITestOutputHelper output) : LiveApiTest(factory)
{
    [Fact]
    public async Task Only_current_host_receives_coalesced_progress_and_changes_supersede_old_counts()
    {
        using var host = await Member();
        var room = await Lobby(host, await Document());
        using var previous = await Connect(host, room);
        using var player = await Join(room, "One");
        using var phone = await Connect(player, room);
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        var revision = round.GetProperty("revision").GetInt64();
        var bus = Factory.Services.GetRequiredService<LiveBus>();
        Task<string?> HostId() => DbContext.LiveRooms.Where(r => r.Id == room.Id)
            .Select(r => r.HostConnection).SingleAsync();
        var oldId = (await HostId())!;
        using var current = await Connect(host, room);
        var hostId = (await HostId())!;
        Assert.NotEqual(oldId, hostId);
        var playerId = (await DbContext.LiveSeats.Where(s => s.RunId == room.Id)
            .Select(s => s.Connection).SingleAsync())!;

        // Drive the post-commit event sink directly so database latency cannot spread out this burst.
        await bus.ProgressAsync(room.Id, revision, playerId, 1, 100);
        await bus.ProgressAsync(room.Id, revision, oldId, 1, 100);
        for (var i = 1; i <= 90; i++) await bus.ProgressAsync(room.Id, revision, hostId, i, 100);
        var counts = new List<int>();
        await foreach (var message in Messages(current))
        {
            Assert.Equal("Progress", message.GetProperty("target").GetString());
            counts.Add(message.GetProperty("arguments")[0].GetProperty("answered").GetInt32());
            if (counts[^1] == 90) break;
        }
        Assert.Equal(1, counts[0]);
        Assert.True(counts.Count < 90);
        await bus.ProgressAsync(room.Id, revision, hostId, 91, 100);
        await bus.ChangedAsync(room.Id, revision);
        await Event(current, "Changed");
        await Task.Delay(200);
        await Post(Client, $"/api/admin/runs/{room.Id}/stop", new { });
        var end = (await State(host, room)).GetProperty("revision").GetInt64();
        await Task.WhenAll(FinalAndClose(phone, room, end), FinalAndClose(current, room, end));
    }

    [Fact]
    public async Task Closing_one_room_releases_an_unresponsive_socket_and_leaves_the_other_room_active()
    {
        using var host = await Member();
        using var other = await Member();
        var room = await Lobby(host, await Document());
        var active = await Lobby(other, await Document());
        using var h = await Connect(host, room);
        using var player = await Join(room, "Silent");
        using var silent = await Connect(player, room);
        using var second = await Connect(other, active);
        var bus = Factory.Services.GetRequiredService<LiveBus>();
        var runtime = Factory.Services.GetRequiredService<RuntimeSampler>();
        await Post(Client, $"/api/admin/runs/{room.Id}/stop", new { });
        var stopped = await State(host, room);
        await FinalAndClose(h, room, stopped.GetProperty("revision").GetInt64(), true);
        // Do not read or acknowledge the close on 'silent'. The server must release it on timeout.
        for (var i = 0; i < 100 && runtime.Read().OpenLiveTransports > 1; i++) await Task.Delay(50);
        Assert.Equal(1, bus.ConnectionCount);
        Assert.Equal(1, runtime.Read().OpenLiveTransports);
        using var joined = await Join(active, "Still playing");
        await Event(second, "Lobby");
        await Post(Client, $"/api/admin/runs/{active.Id}/stop", new { });
        var final = await State(other, active);
        await FinalAndClose(second, active, final.GetProperty("revision").GetInt64(), true);
        await ReleasedAsync();
    }

    [Fact]
    public async Task Progress_reports_the_latest_host_count_during_answer_bursts()
    {
        var audit = Environment.GetEnvironmentVariable("QUIZ_PROGRESS_AUDIT") == "1";
        int count = audit ? 30 : 5, rounds = audit ? 5 : 2;
        using var host = await Member();
        var doc = await Document(rounds);
        var room = await Lobby(host, doc);
        using var h = await Connect(host, room);
        var players = new List<HttpClient>();
        var sockets = new List<WebSocket>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                var player = await Join(room, $"Player {i}");
                players.Add(player);
                sockets.Add(await Connect(player, room));
            }
            var state = await Post(host, room.Path + "/start", new { room.Revision });
            for (var i = 0; i < rounds; i++)
            {
                await Event(h, "Changed");
                var round = state.GetProperty("revision").GetInt64();
                var start = Stopwatch.GetTimestamp();
                var received = 0;
                double first = 0;
                async Task<long> Progress()
                {
                    var previous = 0;
                    await foreach (var message in Messages(h))
                    {
                        Assert.Equal("Progress", message.GetProperty("target").GetString());
                        var data = message.GetProperty("arguments")[0];
                        Assert.Equal(room.Id, data.GetProperty("runId").GetGuid());
                        Assert.Equal(round, data.GetProperty("revision").GetInt64());
                        Assert.Equal(count, data.GetProperty("total").GetInt32());
                        var answered = data.GetProperty("answered").GetInt32();
                        Assert.InRange(answered, previous + 1, count - 1);
                        previous = answered;
                        if (++received == 1) first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        if (answered == count - 1) return Stopwatch.GetTimestamp();
                    }
                    throw new InvalidOperationException("Missing host progress.");
                }
                var progress = Progress();
                Task<JsonElement> Submit(HttpClient player) => Post(player, room.Path + "/answers",
                    Answer(state, doc.Questions![i]));
                await Task.WhenAll(players.SkipLast(1).Select(Submit));
                var submitted = Stopwatch.GetTimestamp();
                var tail = Math.Max(0, Stopwatch.GetElapsedTime(submitted, await progress).TotalMilliseconds);
                var closing = Stopwatch.GetTimestamp();
                var changed = Event(h, "Changed");
                state = await Submit(players[^1]);
                await changed;
                output.WriteLine($"WAVE count={received} firstMs={first:F1} tailMs={tail:F1} " +
                    $"changeMs={Stopwatch.GetElapsedTime(closing).TotalMilliseconds:F1}");
                if (i == rounds - 1) break;
                var board = await Post(host, room.Path + "/next", new { revision = state.GetProperty("revision") });
                await Event(h, "Changed");
                state = await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });
            }
            Assert.Equal("finished", state.GetProperty("phase").GetString());
            var end = Stopwatch.GetTimestamp();
            var revision = state.GetProperty("revision").GetInt64();
            await Task.WhenAll(sockets.Select(socket => FinalAndClose(socket, room, revision)));
            await foreach (var extra in Messages(h)) Assert.Fail($"Unexpected event {extra}.");
            await ReleasedAsync();
            output.WriteLine($"CLOSED sockets={count + 1} elapsedMs={Stopwatch.GetElapsedTime(end).TotalMilliseconds:F1}");
        }
        finally
        {
            foreach (var socket in sockets) socket.Dispose();
            foreach (var player in players) player.Dispose();
        }
    }
}
