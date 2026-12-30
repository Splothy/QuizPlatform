using System.Net.Http.Json;
using Application.Quizzes.Play;
using Domain.Quizzes;
using Domain.Quizzes.Play;
using Microsoft.EntityFrameworkCore;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class PlayResultsTests(IntegrationTestWebFactory factory) : PlayApiTest(factory)
{
    [Fact]
    public async Task ExistingAttemptCanFetchAnImageAtTheReadThresholdButAnotherCannotStart()
    {
        using var owner = await Member();
        using var guest = await Visitor();
        using var other = await Visitor();
        var image = await Upload(owner);
        var doc = (await Document()) with { Questions = [Question() with { Image = new(image) }] };
        var draft = await Create(owner, doc);
        await Publish(owner, draft);
        var current = AttemptPath(await Start(guest, draft.Id));
        var now = DateTime.UtcNow;
        var usage = DbContext.StorageUsage.Where(u => u.Id == now.Year * 100 + now.Month);
        var initial = await usage.Select(u => u.Reads).SingleAsync();
        try
        {
            await usage.ExecuteUpdateAsync(s => s.SetProperty(u => u.Reads, 9_000_000L));
            var rules = await Get(other, $"{Root}/{draft.Id}/rules");
            var tab = Guid.NewGuid();
            SetTab(other, tab);
            var input = new StartInput(Guid.NewGuid(), tab, rules.GetProperty("versionId").GetGuid());
            Assert.Equal(ServiceUnavailable, (await other.PostAsJsonAsync($"{Root}/{draft.Id}/attempts", input)).StatusCode);
            Assert.Equal(OK, (await guest.GetAsync($"{current}/media/{image}")).StatusCode);
            await Post(guest, current + "/answers", Pick(doc.Questions![0]));
            Assert.Equal(1, await DbContext.Attempts.CountAsync(a => a.Scope == draft.Id && a.FinishedAt != null));
        }
        finally { await usage.ExecuteUpdateAsync(s => s.SetProperty(u => u.Reads, initial)); }
    }

    [Fact]
    public async Task HistoryPagesArePrivateAndExcludeActiveOrExpiredAttempts()
    {
        using var owner = await Member();
        using var visitor = await Visitor();
        using var other = await Visitor();
        var doc = await Document();
        var draft = await Create(owner, doc);
        await Publish(owner, draft);
        var earlier = AttemptPath(await Start(other, draft.Id));
        await Post(other, earlier + "/answers", Pick(doc.Questions![0]));
        var first = AttemptPath(await Start(visitor, draft.Id));
        await Post(visitor, first + "/answers", Pick(doc.Questions[0]));
        var item = (await Get(visitor, "/api/attempts/mine")).GetProperty("items")[0];
        var id = item.GetProperty("participantId").GetGuid();
        var seed = await DbContext.Attempts.AsNoTracking().SingleAsync(a => a.ParticipantId == id);
        var participant = await DbContext.Participants.SingleAsync(p => p.Id == id);
        for (var i = 1; i <= 101; i++)
        {
            var finished = seed.FinishedAt!.Value.AddMinutes(-i);
            var attempt = new Attempt
            {
                ParticipantId = id, PlayerId = seed.PlayerId, Scope = seed.Scope, RunId = seed.RunId,
                DeviceId = seed.DeviceId, RequestId = Guid.NewGuid(), Rules = seed.Rules,
                StartedAt = finished.AddSeconds(-1), FinishedAt = finished, LastSeen = finished,
                QuestionStart = finished.AddSeconds(-1), State = seed.State, Points = seed.Points, Correct = seed.Correct,
                ExpiresAt = i == 101 ? DateTime.UtcNow.AddMinutes(-1) : seed.ExpiresAt
            };
            DbContext.Attempts.Add(attempt);
            participant.Started++;
            participant.Record(attempt, finished, i);
        }
        await DbContext.SaveChangesAsync();
        await Start(visitor, draft.Id);
        var path = $"/api/participants/{id}/attempts";
        Assert.Equal(NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(BadRequest, (await visitor.GetAsync(path + "?pageSize=101")).StatusCode);
        var p1 = await Get(visitor, path + "?pageSize=100");
        var p2 = await Get(owner, path + "?pageSize=100&page=2");
        Assert.Equal(101, p1.GetProperty("total").GetInt32());
        Assert.Equal(101, p2.GetProperty("total").GetInt32());
        Assert.Equal(seed.Id, p1.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(100, p1.GetProperty("items").GetArrayLength());
        var last = Assert.Single(p2.GetProperty("items").EnumerateArray());
        Assert.DoesNotContain(p1.GetProperty("items").EnumerateArray(),
            a => a.GetProperty("id").GetGuid() == last.GetProperty("id").GetGuid());
        Assert.DoesNotContain("answer", p1.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(101, (await Get(Client, path)).GetProperty("total").GetInt32());
        var summary = await Get(owner, $"{Root}/{draft.Id}/statistics");
        Assert.Equal(2, summary.GetProperty("history").GetArrayLength());
        Assert.Equal(102, (await Get(visitor, "/api/attempts/mine")).GetProperty("items")[0].GetProperty("completed").GetInt32());
        await DbContext.Quizzes.Where(q => q.Id == new QuizId(draft.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.DeletedAt, DateTime.UtcNow.AddDays(-1)));
        Assert.Equal(NotFound, (await visitor.GetAsync(path)).StatusCode);
        Assert.Equal(NotFound, (await Client.GetAsync(path)).StatusCode);
    }
}
