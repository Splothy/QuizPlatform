using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using Domain.Quizzes.Editor;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Api.Tests.Integration;

public partial class LiveTests
{
    [Fact]
    public async Task Mixed_archive_rolls_back_all_parts_and_can_finish_on_retry()
    {
        using var host = await Member();
        var questions = Enumerable.Range(1, 3).Select(i =>
            new Prompt(Guid.NewGuid(), "text", $"Text {i}", Accepted: ["Kyiv"], Seconds: 0)).ToArray();
        var room = await Lobby(host, (await Document()) with { Questions = questions });
        using var h = await Connect(host, room);
        async Task<HttpClient> Player(string name, byte part)
        {
            var client = await Join(room, name);
            // Make the two storage groups deterministic before opening a socket.
            var bytes = Guid.NewGuid().ToByteArray();
            bytes[0] = part;
            await DbContext.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE live_seats SET id = {new Guid(bytes)} WHERE run_id = {room.Id} AND name = {name}");
            return client;
        }
        async Task<JsonElement> Advance(JsonElement review)
        {
            var board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
            return await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });
        }
        object Submit(JsonElement state, int index) => new
        {
            round = state.GetProperty("revision"),
            input = new { questionId = questions[index].Id, requestId = Guid.NewGuid(), revision = 0,
                confirm = true, answer = new { text = "Kyiv" } }
        };

        using var one = await Player("One", 0);
        using var s1 = await Connect(one, room);
        var start = await Post(host, room.Path + "/start", new { room.Revision });
        var first = Submit(start, 0);
        var second = await Advance(await Post(one, room.Path + "/answers", first));
        // Existing rooms get part zero for all rounds archived before the migration.
        await DbContext.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE live_answer_batches SET part = 0 WHERE run_id = {room.Id}");
        using var two = await Player("Two", 1);
        using var s2 = await Connect(two, room);
        var answer = Submit(second, 1);
        await Post(one, room.Path + "/answers", answer);
        var last = await Advance(await Post(two, room.Path + "/answers", Submit(second, 1)));
        foreach (var previous in new[] { first, answer })
            Assert.True((await Post(one, room.Path + "/answers", previous)).GetProperty("replay").GetBoolean());

        // Force a unique constraint failure after the first group's SaveChanges.
        var run = await DbContext.PlayRuns.AsNoTracking().SingleAsync(r => r.Id == room.Id);
        var seats = DbContext.LiveSeats.Where(s => s.RunId == room.Id);
        var duplicate = new Domain.Quizzes.Play.Participant
        {
            QuizId = run.QuizId, Scope = room.Id, Name = "Two", PrivateName = "Two",
            PlayerId = await seats.Where(s => s.Name == "Two").Select(s => s.PlayerId).SingleAsync(),
            Variant = await DbContext.QuizVersions.Where(v => v.Id == run.VersionId).Select(v => v.Variant).SingleAsync()
        };
        DbContext.Participants.Add(duplicate);
        await DbContext.SaveChangesAsync();
        await Post(one, room.Path + "/answers", Submit(last, 2));
        var final = Submit(last, 2);
        using var conflict = await two.PostAsJsonAsync(room.Path + "/answers", final);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == room.Id));
        Assert.False(await seats.AnyAsync(s => s.AttemptId != null));
        Assert.Equal(3, await DbContext.LiveAnswerBatches.CountAsync(b => b.RunId == room.Id));
        Assert.Null(await DbContext.LiveRooms.Where(r => r.Id == room.Id).Select(r => r.EndedAt).SingleAsync());

        DbContext.Participants.Remove(duplicate);
        await DbContext.SaveChangesAsync();
        Assert.Equal("finished", (await Post(two, room.Path + "/answers", final)).GetProperty("phase").GetString());
        var reports = await DbContext.Attempts.Where(a => a.RunId == room.Id)
            .Select(a => new { a.PlayerId, a.State }).ToListAsync();
        Assert.Equal(2, reports.Count);
        foreach (var report in reports)
        {
            using var json = JsonDocument.Parse(report.State);
            var ids = json.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetGuid());
            Assert.Equal(questions.Skip(report.PlayerId == duplicate.PlayerId ? 1 : 0).Select(q => q.Id), ids);
        }
        Assert.False(await DbContext.LiveAnswerBatches.AnyAsync(b => b.RunId == room.Id));
    }

    [Fact]
    public async Task Long_text_finish_preserves_every_answer_and_rank()
    {
        var full = Environment.GetEnvironmentVariable("QUIZ_FINISH_AUDIT") == "1";
        int players = full ? 50 : 6, rounds = full ? 50 : 5;
        using var host = await Member();
        var questions = Enumerable.Range(0, rounds).Select(i =>
            new Prompt(Guid.NewGuid(), "text", $"Text {i}", Accepted: ["Kyiv"], Seconds: 0)).ToArray();
        var room = await Lobby(host, (await Document()) with { Questions = questions }, new { game = false });
        using var h = await Connect(host, room);
        var clients = new List<HttpClient>();
        var sockets = new List<WebSocket> { h };
        var ids = Enumerable.Range(0, players).ToArray();
        try
        {
            foreach (var i in ids)
            {
                var player = await Join(room, $"Student {i}");
                clients.Add(player);
                sockets.Add(await Connect(player, room));
            }
            var state = await Post(host, room.Path + "/start", new { room.Revision });
            var ping = Stopwatch.GetTimestamp();
            for (var n = 0; n < rounds; n++)
            {
                if (Stopwatch.GetElapsedTime(ping).TotalSeconds >= 6)
                {
                    await Task.WhenAll(sockets.Select(s => s.SendAsync(new ArraySegment<byte>("{\"type\":6}\u001e"u8.ToArray()),
                        WebSocketMessageType.Text, true, default)));
                    ping = Stopwatch.GetTimestamp();
                }
                var revision = state.GetProperty("revision");
                var questionId = questions[n].Id;
                await Task.WhenAll(ids.Select(i => Post(clients[i], room.Path + "/answers", new
                {
                    round = revision,
                    input = new { questionId, requestId = Guid.NewGuid(), revision = 0, confirm = false,
                        answer = new { text = TextAnswer(i, n) } }
                })));
                var close = new { revision, questionId, confirm = true };
                if (n == rounds - 1)
                {
                    state = full ? await MeasureFinish(() => Post(host, room.Path + "/close-question", close)) :
                        await Post(host, room.Path + "/close-question", close);
                    break;
                }
                var review = await Post(host, room.Path + "/close-question", close);
                var board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
                state = await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });
            }
            Assert.Equal("finished", state.GetProperty("phase").GetString());
            Assert.False(await DbContext.LiveAnswerBatches.AnyAsync(b => b.RunId == room.Id));
            var results = from s in DbContext.LiveSeats
                          join a in DbContext.Attempts on s.AttemptId equals a.Id
                          join p in DbContext.Participants on a.ParticipantId equals p.Id
                          where s.RunId == room.Id
                          select new { s.Name, p.LivePlace, a.State, a.Correct, a.Points };
            var places = new List<int>();
            await foreach (var row in results.AsAsyncEnumerable())
            {
                int player = int.Parse(row.Name.Split(' ')[1]);
                places.Add(row.LivePlace!.Value);
                Assert.Equal(player == 0 ? 1 : 0, row.Correct);
                Assert.Equal(1000L * row.Correct, row.Points);
                if (player == 0) Assert.Equal(1, row.LivePlace);
                using var history = JsonDocument.Parse(row.State);
                Assert.Equal(rounds, history.RootElement.GetArrayLength());
                for (var n = 0; n < rounds; n++)
                {
                    var entry = history.RootElement[n];
                    Assert.Equal(questions[n].Id, entry.GetProperty("id").GetGuid());
                    Assert.Equal(TextAnswer(player, n), entry.GetProperty("answer").GetProperty("text").GetString());
                }
            }
            Assert.Equal(Enumerable.Range(1, players), places.Order());
        }
        finally
        {
            foreach (var socket in sockets.Skip(1)) socket.Dispose();
            foreach (var client in clients) client.Dispose();
        }
    }

    private static string TextAnswer(int player, int round)
    {
        if (player == 0 && round == 0) return "Kyiv";
        var prefix = $"Гравець {player}, запитання {round}: \"Київ\" <>&\\\n";
        var rng = new Random(player * 1000 + round);
        return prefix + new string(Enumerable.Range(0, QuizLimits.TextAnswer - prefix.Length)
            .Select(_ => (char)('а' + rng.Next(32))).ToArray());
    }

    // Sample only the final host request. The test process includes the idle clients.
    private async Task<JsonElement> MeasureFinish(Func<Task<JsonElement>> finish)
    {
        var heap = GC.GetTotalMemory(true);
        var rss = Environment.WorkingSet;
        var maxHeap = heap;
        var maxRss = rss;
        void Sample()
        {
            maxHeap = Math.Max(maxHeap, GC.GetTotalMemory(false));
            maxRss = Math.Max(maxRss, Environment.WorkingSet);
        }
        var allocated = GC.GetTotalAllocatedBytes(true);
        var start = Stopwatch.GetTimestamp();
        var request = finish();
        while (!request.IsCompleted)
        {
            Sample();
            await Task.Delay(5);
        }
        var result = await request;
        Sample();
        output.WriteLine($"FINISH elapsedMs={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} " +
            $"heap={heap} maxHeap={maxHeap} rss={rss} maxRss={maxRss} allocated={GC.GetTotalAllocatedBytes(true) - allocated}");
        return result;
    }
}
