using System.IO.Compression;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Api.Tests.Integration;

public partial class LiveTests
{
    [Fact]
    public async Task Advancing_a_legacy_room_preserves_already_graded_answers()
    {
        using var host = await Member();
        var doc = await Document(3);
        var room = await Lobby(host, doc);
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var socket = await Connect(player, room);
        var start = await Post(host, room.Path + "/start", new { room.Revision });
        var first = Answer(start, doc.Questions![0]);
        var review = await Post(player, room.Path + "/answers", first);
        var seats = DbContext.LiveSeats.Where(s => s.RunId == room.Id);
        var saved = await seats.Select(s => s.History).SingleAsync();
        var board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
        var second = await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });

        // Recreate the pre-migration state during question two.
        await DbContext.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM live_answer_batches WHERE run_id = {room.Id}");
        await seats.ExecuteUpdateAsync(s => s.SetProperty(x => x.History, saved));
        review = await Post(player, room.Path + "/answers", Answer(second, doc.Questions[1]));
        board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
        var last = await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });
        Assert.True((await Post(player, room.Path + "/answers", first)).GetProperty("replay").GetBoolean());
        await Post(player, room.Path + "/answers", Answer(last, doc.Questions[2]));
        var attempt = await DbContext.Attempts.SingleAsync(a => a.RunId == room.Id);
        using var state = JsonDocument.Parse(attempt.State);
        Assert.Equal(doc.Questions.Select(q => q.Id),
            state.RootElement.EnumerateArray().Select(e => e.GetProperty("id").GetGuid()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Archived_rounds_support_replay_and_are_removed_at_the_end(bool cancel)
    {
        using var host = await Member();
        var poll = Question("poll") with { Anonymous = true };
        var first = Question();
        var last = Question();
        var room = await Lobby(host, (await Document()) with { Questions = [poll, first, last] });
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var socket = await Connect(player, room);

        async Task<JsonElement> Advance(JsonElement review)
        {
            var board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
            return await Post(host, room.Path + "/next", new { revision = board.GetProperty("revision") });
        }
        Task<byte[][]> Batches() => DbContext.Database.SqlQuery<byte[]>($"""
            SELECT payload AS "Value" FROM live_answer_batches WHERE run_id = {room.Id} ORDER BY position
            """).ToArrayAsync();

        var start = await Post(host, room.Path + "/start", new { room.Revision });
        var vote = Answer(start, poll);
        var second = await Advance(await Post(player, room.Path + "/answers", vote));
        using (var stream = new BrotliStream(new MemoryStream(Assert.Single(await Batches())), CompressionMode.Decompress))
        using (var reader = new StreamReader(stream))
            Assert.DoesNotContain("selected", await reader.ReadToEndAsync());

        var answer = Answer(second, first);
        var third = await Advance(await Post(player, room.Path + "/answers", answer));
        Assert.Equal(2, (await Batches()).Length);
        Assert.Equal("[]", await DbContext.LiveSeats.Where(s => s.RunId == room.Id).Select(s => s.History).SingleAsync());
        Assert.True((await Post(player, room.Path + "/answers", vote)).GetProperty("replay").GetBoolean());
        Assert.True((await Post(player, room.Path + "/answers", answer)).GetProperty("replay").GetBoolean());
        Assert.Equal(System.Net.HttpStatusCode.Conflict,
            (await player.PostAsJsonAsync(room.Path + "/answers", Answer(second, first))).StatusCode);

        if (cancel)
        {
            await Post(Client, $"/api/admin/runs/{room.Id}/stop", new { });
            Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == room.Id));
        }
        else
        {
            await Post(player, room.Path + "/answers", Answer(third, last, 1));
            var attempt = await DbContext.Attempts.SingleAsync(a => a.RunId == room.Id);
            Assert.DoesNotContain("requestId", attempt.State);
            var report = await Send(host.GetAsync($"/api/attempts/{attempt.Id}/report"));
            var details = report.GetProperty("details");
            Assert.Equal(2, details.GetArrayLength());
            Assert.Equal(first.Id, details[0].GetProperty("id").GetGuid());
            Assert.True(details[0].GetProperty("score").GetProperty("correct").GetBoolean());
            Assert.Equal(last.Id, details[1].GetProperty("id").GetGuid());
            Assert.False(details[1].GetProperty("score").GetProperty("correct").GetBoolean());
            var choices = report.GetProperty("statistics").GetProperty("choices");
            Assert.Equal(2, choices.GetArrayLength());
            Assert.All(choices.EnumerateArray(), x => Assert.Equal(1, x.GetProperty("votes").GetInt32()));
        }
        Assert.Empty(await Batches());
    }
}
