using System.Text.Json;
using Infrastructure.Live;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class LiveStandingsTests(IntegrationTestWebFactory factory) : LiveApiTest(factory)
{
    [Fact]
    public async Task Standings_follow_late_joins_exclusion_and_reentry_without_a_revision_change()
    {
        using var host = await Member();
        var doc = await Document(2);
        var room = await Lobby(host, doc);
        using var h = await Connect(host, room);
        using var one = await Join(room, "One");
        using var a = await Connect(one, room);
        var seatId = (await State(host, room)).GetProperty("lobby")[0].GetProperty("id").GetGuid();
        using var two = await Join(room, "Two");
        using var b = await Connect(two, room);
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        await Post(one, room.Path + "/answers", Answer(round, doc.Questions![0]));
        var review = await Post(two, room.Path + "/answers", Answer(round, doc.Questions[0], 1));
        var cache = Factory.Services.GetRequiredService<LiveStandingsCache>();
        var first = cache.Get(room.Id)!;
        var board = await Post(host, room.Path + "/next", new { revision = review.GetProperty("revision") });
        var revision = board.GetProperty("revision");
        Assert.Same(first.Places, cache.Get(room.Id)!.Places);
        Assert.Same(first.Top, cache.Get(room.Id)!.Top);
        Assert.Equal(2, (await State(two, room)).GetProperty("personal").GetProperty("place").GetInt32());
        using var late = await Join(room, "Late");
        var joined = await State(late, room);
        Assert.Equal(3, joined.GetProperty("board").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, joined.GetProperty("personal").GetProperty("correct").ValueKind);
        await Post(host, room.Path + "/remove", new { revision, seatId });
        Assert.Equal(NotFound, (await one.GetAsync(room.Path + "/live")).StatusCode);
        await Post(host, room.Path + "/block", new { revision, seatId });
        var hidden = await State(two, room);
        Assert.Equal(1, hidden.GetProperty("personal").GetProperty("place").GetInt32());
        Assert.Equal(2, hidden.GetProperty("board").GetArrayLength());
        Assert.DoesNotContain("One", hidden.GetProperty("board").ToString());
        await Post(host, room.Path + "/unblock", new { revision, seatId });
        Assert.Equal(NotFound, (await one.GetAsync(room.Path + "/live")).StatusCode);
        await Post(one, "/api/runs/join", new { room.Code });
        var restored = await State(one, room);
        Assert.Equal(1, restored.GetProperty("personal").GetProperty("place").GetInt32());
        Assert.Equal("One", restored.GetProperty("board")[0].GetProperty("name").GetString());
        await Post(Client, $"/api/admin/runs/{room.Id}/stop", new { });
        Assert.Null(cache.Get(room.Id));
    }

    [Fact]
    public async Task Final_standings_expire_and_the_database_returns_the_same_private_view()
    {
        using var host = await Member();
        var doc = await Document(1);
        var room = await Lobby(host, doc);
        using var h = await Connect(host, room);
        using var player = await Join(room, "One");
        using var a = await Connect(player, room);
        var round = await Post(host, room.Path + "/start", new { room.Revision });
        await Post(player, room.Path + "/answers", Answer(round, doc.Questions![0]));
        var cache = Factory.Services.GetRequiredService<LiveStandingsCache>();
        Assert.NotNull(cache.Get(room.Id));
        var state = await State(player, room);
        var id = state.GetProperty("resultId").GetGuid();
        using var outsider = await Member();
        Assert.Equal(NotFound, (await outsider.GetAsync(room.Path + "/live")).StatusCode);
        Assert.Equal(NotFound, (await outsider.GetAsync($"/api/attempts/{id}/result")).StatusCode);
        var result = await Send(player.GetAsync($"/api/attempts/{id}/result"));
        var board = await Send(player.GetAsync(room.Path + "/leaderboard"));
        Assert.Equal(1, result.GetProperty("place").GetInt32());
        Assert.Equal(1, board.GetProperty("items")[0].GetProperty("place").GetInt32());
        await Task.Delay(TimeSpan.FromSeconds(11));
        Assert.Null(cache.Get(room.Id));
        var fallback = await State(player, room);
        foreach (var field in fallback.EnumerateObject().Where(f => f.Name != "serverNow"))
            Assert.Equal(field.Value.GetRawText(), state.GetProperty(field.Name).GetRawText());
    }
}
