using System.Net.Http.Json;
using System.Text.Json;
using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Domain.Quizzes.Editor;
using Infrastructure.Play;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class CatalogReportTests(IntegrationTestWebFactory factory) : PlayApiTest(factory)
{
    [Fact]
    public async Task CatalogRankingExpiresScoresSeparatelyAndKeepsPersonalRecords()
    {
        using var owner = await Member();
        using var player = await Member();
        var doc = await Document(2);
        var d = await Create(owner, doc);
        await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        var board = path + "/leaderboard";
        var old = DateTime.UtcNow.AddDays(-8);
        var recent = DateTime.UtcNow.AddDays(-6);
        var questions = doc.Questions!;
        async Task<string> Play(int first, int second)
        {
            var attempt = AttemptPath(await Start(player, d.Id));
            await Post(player, attempt + "/answers", Pick(questions[0], first));
            await Post(player, attempt + "/answers", Pick(questions[1], second));
            return attempt;
        }

        var record = await Play(0, 0);
        var participant = DbContext.Participants.Where(p => p.Scope == d.Id);
        var pid = await participant.Select(p => p.Id).SingleAsync();
        var retries = DbContext.CatalogRetries.Where(r => r.ParticipantId == pid);
        Assert.False(await retries.AnyAsync());
        await DbContext.Attempts.Where(a => a.Scope == d.Id).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.FinishedAt, old).SetProperty(a => a.StartedAt, old.AddSeconds(-5)));
        await participant.ExecuteUpdateAsync(s => s.SetProperty(p => p.BestAt, old)
            .SetProperty(p => p.LastCompletion, old));
        Assert.Equal(0, (await Get(player, board)).GetProperty("total").GetInt32());
        var second = await Play(0, 1);
        await retries.ExecuteUpdateAsync(s => s.SetProperty(r => r.FinishedAt, recent));
        await Play(1, 1);
        var current = await Get(player, board);
        Assert.Equal(1, current.GetProperty("total").GetInt32());
        Assert.Equal(50, current.GetProperty("items")[0].GetProperty("percent").GetDecimal());
        Assert.Equal(1, (await Get(player, second + "/result")).GetProperty("place").GetInt32());
        var previous = await Get(player, record + "/result");
        Assert.Equal(JsonValueKind.Null, previous.GetProperty("place").ValueKind);
        Assert.Equal(2000, previous.GetProperty("points").GetInt32());

        await retries.Where(r => r.Points == 1000).ExecuteUpdateAsync(s => s.SetProperty(r => r.FinishedAt, old));
        Assert.Equal(0, (await Get(player, board)).GetProperty("items")[0].GetProperty("points").GetInt32());
        await DbContext.Attempts.Where(a => a.Scope == d.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ExpiresAt, old));
        await using var scope = Factory.Services.CreateAsyncScope();
        var cleanup = scope.ServiceProvider.GetRequiredService<PlayMaintenance>();
        await cleanup.CleanupAsync(default);
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.Scope == d.Id));
        Assert.Equal(1, await retries.CountAsync());
        Assert.Equal(1, (await Get(player, board)).GetProperty("total").GetInt32());
        await retries.ExecuteUpdateAsync(s => s.SetProperty(r => r.FinishedAt, old));
        Assert.Equal(0, (await Get(player, board)).GetProperty("total").GetInt32());
        await cleanup.CleanupAsync(default);
        Assert.False(await retries.AnyAsync());
        var summary = await participant.AsNoTracking().SingleAsync();
        Assert.Equal(2000, summary.Points);
        Assert.Equal(3, summary.Started);
        Assert.Equal(3, summary.Completed);
    }

    [Fact]
    public async Task InvitationBoardDoesNotExpireWithCatalogScores()
    {
        using var owner = await Member();
        using var player = await Member();
        var doc = await Document();
        var d = await Create(owner, doc);
        await Publish(owner, d);
        var run = await Run(owner, d.Id, new());
        var id = run.GetProperty("id").GetGuid();
        var attempt = AttemptPath(await ByCode(player, run));
        await Post(player, attempt + "/answers", Pick(doc.Questions![0]));
        await DbContext.Participants.Where(p => p.Scope == id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.BestAt, DateTime.UtcNow.AddDays(-8)));
        Assert.Equal(1, (await Get(player, $"/api/runs/{id}/leaderboard")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await Get(player, attempt + "/result")).GetProperty("place").GetInt32());
    }

    [Fact]
    public async Task Copy_totals_are_separate_from_popularity_and_private_participants()
    {
        using var owner = await Member();
        using var copier = await Member();
        using var guest = await Visitor();
        var doc = await Document();
        var quiz = await Create(owner, doc);
        var version = await Publish(owner, quiz);
        var copy = await Read<DraftResult>(await copier.PostAsJsonAsync($"{Root}/{quiz.Id}/duplicate",
            new { version.VersionId, questionIds = doc.Questions!.Select(q => q.Id) }));
        await Publish(copier, copy);
        for (var i = 0; i < 2; i++) await Post(copier, $"{Root}/{copy.Id}/runs", new { rules = new { game = false } });
        var path = AttemptPath(await Start(guest, copy.Id));
        await Post(guest, path + "/answers", Pick(doc.Questions![0]));
        var report = await Get(owner, $"{Root}/{quiz.Id}/statistics");
        Assert.Equal(2, report.GetProperty("copyRuns").GetInt32());
        Assert.Equal(1, report.GetProperty("copyCompletions").GetInt32());
        Assert.Equal(0, report.GetProperty("participants").GetProperty("total").GetInt32());
        Assert.Equal(NotFound, (await owner.GetAsync($"{Root}/{copy.Id}/statistics")).StatusCode);
        var catalog = await Get(guest, Root);
        var cards = catalog.GetProperty("items").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetGuid());
        Assert.Equal(0, cards[quiz.Id].GetProperty("popularity").GetInt32());
        Assert.Equal(1, cards[copy.Id].GetProperty("popularity").GetInt32());
        await DbContext.Participants.Where(p => p.Scope == copy.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.LastCompletion, DateTime.UtcNow.AddDays(-8)));
        var updated = await Get(guest, Root);
        var card = updated.GetProperty("items").EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == copy.Id);
        Assert.Equal(0, card.GetProperty("popularity").GetInt32());
    }

    [Fact]
    public async Task Reports_count_people_and_choices_separately_and_exclude_expired_details()
    {
        using var owner = await Member();
        using var other = await Member();
        using var one = await Visitor();
        using var two = await Visitor();
        var a = new Choice(Guid.NewGuid(), "A", Correct: true);
        var b = new Choice(Guid.NewGuid(), "B", Correct: true);
        var multi = new Prompt(Guid.NewGuid(), "multiple", "Letters?", [a, b, new(Guid.NewGuid(), "C")]);
        var text = new Prompt(Guid.NewGuid(), "text", "Capital?", Accepted: ["Kyiv"]);
        var quiz = await Create(owner, (await Document()) with { Questions = [multi, text] });
        var version = await Publish(owner, quiz);
        var path = $"{Root}/{quiz.Id}/statistics";
        var distribution = $"/api/runs/{version.VersionId}/statistics";
        var first = AttemptPath(await Start(one, quiz.Id));
        var second = AttemptPath(await Start(two, quiz.Id));
        var active = await Get(owner, path);
        Assert.Empty(active.GetProperty("variants").EnumerateArray());
        Assert.Equal(2, active.GetProperty("participants").GetProperty("total").GetInt32());
        await Post(one, first + "/answers", new AnswerInput(multi.Id, Guid.NewGuid(), 0, new([a.Id, b.Id])));
        await Post(one, first + "/answers", new AnswerInput(text.Id, Guid.NewGuid(), 0, new(Text: "Kyiv")));
        await Post(two, second + "/answers", Pick(multi));
        await Post(two, second + "/answers", new AnswerInput(text.Id, Guid.NewGuid(), 0, new(Text: "Lviv")));
        var data = await Get(owner, distribution);
        Assert.Equal(2, data.GetProperty("questions").GetArrayLength());
        Assert.All(data.GetProperty("questions").EnumerateArray(), q =>
        {
            Assert.Equal(2, q.GetProperty("total").GetInt32());
            Assert.Equal(1, q.GetProperty("correct").GetInt32());
        });
        var choices = data.GetProperty("choices").EnumerateArray().ToDictionary(x => x.GetProperty("choice").GetGuid());
        Assert.Equal(2, choices.Count);
        Assert.Equal(2, choices[a.Id].GetProperty("votes").GetInt32());
        Assert.Equal(50, choices[b.Id].GetProperty("percent").GetDecimal());
        Assert.Equal(NotFound, (await other.GetAsync(distribution)).StatusCode);
        Assert.Equal(NotFound, (await other.GetAsync(path)).StatusCode);
        await DbContext.Attempts.Where(x => x.Scope == quiz.Id && x.Correct == 0)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.ExpiresAt, DateTime.UtcNow.AddDays(-1)));
        var after = await Get(owner, distribution);
        Assert.All(after.GetProperty("questions").EnumerateArray(), q => Assert.Equal(1, q.GetProperty("total").GetInt32()));
        var report = await Get(owner, path + "?variant=1");
        Assert.Equal(2, report.GetProperty("variants")[0].GetProperty("completions").GetInt32());
        Assert.Single(report.GetProperty("history").EnumerateArray());
    }
}
