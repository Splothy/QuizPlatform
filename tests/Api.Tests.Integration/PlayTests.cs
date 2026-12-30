using System.Net.Http.Json;
using System.Text.Json;
using Application.Quizzes.Editor;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Application.Quizzes.Play;
using Domain.Quizzes.Play;
using Infrastructure.Play;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class DraftPlayTests(IntegrationTestWebFactory factory) : PlayApiTest(factory)
{
    [Fact]
    public async Task ClearingDraftRetainsRevisionAndReplayButDoesNotCountAsAnAnswer()
    {
        using var owner = await Member();
        var doc = await Document();
        var draft = await Create(owner, doc);
        await Publish(owner, draft);
        var path = AttemptPath(await Start(owner, draft.Id));
        var pick = Pick(doc.Questions![0], confirm: false);
        await Post(owner, path + "/answers", pick);
        var clear = pick with { RequestId = Guid.NewGuid(), Revision = 1, Answer = new ResponseInput() };
        await Post(owner, path + "/answers", clear);
        var q = (await Post(owner, path + "/answers", clear)).GetProperty("question");
        Assert.False(q.GetProperty("answered").GetBoolean());
        Assert.Equal(2, q.GetProperty("revision").GetInt32());
        Assert.True((await Post(owner, path + "/finish", new { })).GetProperty("confirmationRequired").GetBoolean());
    }

}

public sealed class PlayTests(IntegrationTestWebFactory factory) : PlayApiTest(factory)
{
    [Fact]
    public async Task InvitationsUseTheCheckedPublicationAndTheirOwnTimers()
    {
        using var owner = await Member();
        using var guest = await Visitor();
        Assert.Equal(OK, (await guest.GetAsync("/api/avatars")).StatusCode);
        var draft = await Create(owner, await Document());
        var version = await Publish(owner, draft, "private");
        var path = $"{Root}/{draft.Id}/runs";
        var rules = new PlayRules(Overrides: new(13, 65, true, false));
        var data = new CreateRun(rules, VersionId: version.VersionId);
        Assert.Equal(Conflict, (await owner.PostAsJsonAsync(path, data with { VersionId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(BadRequest, (await owner.PostAsJsonAsync(path, data with { Rules = rules with { Free = true } })).StatusCode);
        foreach (var custom in new[] { true, false })
        {
            var run = (await Post(owner, path, custom ? data : new CreateRun(new PlayRules()))).GetProperty("run");
            var entry = await Post(guest, "/api/runs/join", new { key = run.GetProperty("key").GetGuid() });
            Assert.Equal(custom ? 13 : 30, entry.GetProperty("timers")[0].GetInt32());
            if (custom) Assert.Equal(65, entry.GetProperty("totalSeconds").GetInt32());
            await ByCode(guest, run);
        }
    }

    [Fact]
    public async Task AccountDeletionWaitsForTheAttemptAndOnlyRestoresQuizzesDeletedWithTheOwnerForOneDay()
    {
        using var owner = await Member();
        var me = await Get(owner, "/api/auth/me");
        var email = me.GetProperty("email").GetString()!;
        var proof = new { password = "Editor-Tests-345" };
        var remove = new { confirm = true, proof };
        var trash = await Create(owner, await Document());
        Assert.Equal(NoContent, (await owner.DeleteAsync($"{Root}/{trash.Id}")).StatusCode);
        var doc = await Document();
        var draft = await Create(owner, doc);
        await Publish(owner, draft);
        var path = AttemptPath(await Start(owner, draft.Id));
        var preview = await Get(owner, "/api/auth/me/deletion");
        Assert.False(preview.GetProperty("canDelete").GetBoolean());
        Assert.Equal(1, preview.GetProperty("alreadyInTrash").GetInt32());
        Assert.Equal(1, preview.GetProperty("quizzesToTrash").GetInt32());
        Assert.Equal(Conflict, (await owner.PostAsJsonAsync("/api/auth/me/delete", remove)).StatusCode);
        await Post(owner, path + "/answers", Pick(doc.Questions![0]));
        Assert.True((await Get(owner, "/api/auth/me/deletion")).GetProperty("canDelete").GetBoolean());
        Assert.Equal(BadRequest, (await owner.PostAsJsonAsync("/api/auth/me/delete", remove with { confirm = false })).StatusCode);
        var quiz = DbContext.Quizzes.AsNoTracking().Where(q => q.Id == new QuizId(draft.Id));
        foreach (var expired in new[] { false, true })
        {
            Assert.Equal(NoContent, (await owner.PostAsJsonAsync("/api/auth/me/delete", remove)).StatusCode);
            Assert.Equal(Unauthorized, (await owner.GetAsync("/api/auth/me")).StatusCode);
            Assert.True((await quiz.SingleAsync()).DeletedWithOwner);
            if (expired)
                await quiz.ExecuteUpdateAsync(s => s.SetProperty(q => q.DeletedAt, DateTime.UtcNow.AddDays(-1)));
            await RefreshCsrfAsync(owner);
            Assert.Equal(Unauthorized, (await owner.PostAsJsonAsync("/api/auth/login", new { email, proof.password })).StatusCode);
            Assert.Equal(NoContent, (await owner.PostAsJsonAsync("/api/auth/restore", new { email, proof })).StatusCode);
            Assert.Equal(expired, (await quiz.SingleAsync()).DeletedAt != null);
            Assert.NotNull((await DbContext.Quizzes.AsNoTracking().SingleAsync(q => q.Id == new QuizId(trash.Id))).DeletedAt);
            await Post(owner, "/api/auth/login", new { email, proof.password });
            await RefreshCsrfAsync(owner);
        }
    }

    [Fact]
    public async Task GraceAfterRetentionKeepsOnlyPersonalScoreEvenWhenBestWasHigher()
    {
        using var owner = await Member();
        using var user = await Visitor();
        using var stranger = await Visitor();
        var doc = (await Document()) with { Defaults = new(Seconds: 0) };
        var draft = await Create(owner, doc);
        await Publish(owner, draft, "private");
        var run = await Run(owner, draft.Id, new(Limit: 2, AllowFinish: true));
        var id = run.GetProperty("id").GetGuid();
        var first = AttemptPath(await ByCode(user, run));
        await Post(user, first + "/answers", Pick(doc.Questions![0]));
        var last = AttemptPath(await ByCode(user, run));
        var cutoff = DateTime.UtcNow.AddMilliseconds(-5);
        await DbContext.PlayRuns.Where(r => r.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.ClosesAt, cutoff).SetProperty(r => r.DetailsUntil, cutoff));
        await Post(user, last + "/answers", Pick(doc.Questions[0], 1));
        var score = await Get(user, last + "/result");
        Assert.False(score.GetProperty("available").GetBoolean());
        Assert.Equal(0, score.GetProperty("points").GetInt32());
        Assert.Equal(JsonValueKind.Null, score.GetProperty("details").ValueKind);
        Assert.Equal(NotFound, (await owner.GetAsync(last + "/report")).StatusCode);
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PlayMaintenance>().CleanupAsync(default);
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == id && a.ExpiresAt <= cutoff));
        Assert.Equal(0, (await Get(user, last + "/result")).GetProperty("points").GetInt32());
        Assert.Equal(NotFound, (await stranger.GetAsync(last + "/result")).StatusCode);
        Assert.Equal(1000, (await DbContext.Participants.SingleAsync(p => p.Scope == id)).Points);
    }

    [Fact]
    public async Task PresentationChangesKeepAttemptsAndEffectiveScoreChangesRenewThem()
    {
        using var owner = await Member();
        using var user = await Visitor();
        var doc = await Document();
        var draft = await Create(owner, doc);
        var v = await Publish(owner, draft);
        var path = $"{Root}/{draft.Id}/rules";
        (await owner.PutAsJsonAsync(path, new CreateRun(new PlayRules(Limit: 1)))).EnsureSuccessStatusCode();
        var attempt = AttemptPath(await Start(user, draft.Id));
        var q = doc.Questions![0];
        await Post(user, attempt + "/answers", Pick(q));
        var updated = doc with
        {
            Defaults = doc.Defaults! with { ShuffleQuestions = true, ShuffleAnswers = true, ShowAnswers = false },
            Questions = [q with { Points = 1000, Seconds = 30 }]
        };
        var saved = await Read<DraftResult>(await Save(owner, draft with { Revision = v.Revision }, updated));
        var second = await Publish(owner, saved);
        Assert.Equal(v.Variant, second.Variant);
        Assert.Equal(0, (await Get(user, path)).GetProperty("remaining").GetInt32());
        saved = await Read<DraftResult>(await Save(owner, saved with { Revision = second.Revision },
            updated with { Questions = [q with { Points = 1200 }] }));
        Assert.Equal(v.Variant + 1, (await Publish(owner, saved)).Variant);
        Assert.Equal(1, (await Get(user, path)).GetProperty("remaining").GetInt32());
    }

    [Fact]
    public async Task PollSelectionModeIsEnforcedInPreviewAndPlayAndStartsANewVote()
    {
        using var owner = await Member();
        using var user = await Visitor();
        var q = Question("poll") with { SingleChoice = true, Anonymous = true };
        var doc = (await Document()) with { Questions = [q] };
        var draft = await Create(owner, doc);
        var path = $"{Root}/{draft.Id}";
        var preview = await Get(owner, path + "/preview");
        Assert.True(preview.GetProperty("questions")[0].GetProperty("singleChoice").GetBoolean());
        var both = new ResponseInput(q.Options!.Select(o => o.Id).ToArray());
        Assert.Equal(BadRequest, (await owner.PostAsJsonAsync(path + "/preview/answer",
            new { draft.Revision, questionId = q.Id, answer = both, elapsedMs = 0, game = false })).StatusCode);
        var v = await Publish(owner, draft);
        var start = await Start(user, draft.Id);
        Assert.True(start.GetProperty("question").GetProperty("singleChoice").GetBoolean());
        var url = AttemptPath(start) + "/answers";
        Assert.Equal(BadRequest, (await user.PostAsJsonAsync(url, Pick(q) with { Answer = both })).StatusCode);
        await Post(user, url, Pick(q));
        Assert.True((await Get(user, path + "/rules")).GetProperty("votingClosed").GetBoolean());
        var changed = doc with { Questions = [q with { SingleChoice = false }] };
        var saved = await Read<DraftResult>(await Save(owner, draft with { Revision = v.Revision }, changed));
        var next = await Publish(owner, saved);
        Assert.Equal(v.Variant + 1, next.Variant);
        var again = await Start(user, draft.Id);
        await Post(user, AttemptPath(again) + "/answers", Pick(q) with { Answer = both });
        var counts = await DbContext.Polls.Where(p => p.QuestionId == q.Id).Select(p => p.Counts).ToListAsync();
        Assert.Equal(2, counts.Count);
        Assert.Contains(counts, c => c.SequenceEqual([1, 1]));
    }

    [Fact]
    public async Task ReplayedStartAndAnswerUseOneAttemptAndOneScore()
    {
        using var owner = await Member();
        using var visitor = await Visitor();
        var doc = await Document(2);
        var d = await Create(owner, doc);
        var v = await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        await Get(visitor, path + "/rules");
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.Scope == d.Id));
        var tab = Guid.NewGuid();
        SetTab(visitor, tab);
        var start = new StartInput(Guid.NewGuid(), tab, v.VersionId);
        var both = await Task.WhenAll(Post(visitor, path + "/attempts", start), Post(visitor, path + "/attempts", start));
        var a = AttemptPath(both[0]);
        Assert.Equal(a, AttemptPath(both[1]));
        Assert.DoesNotContain("correct", both[0].ToString(), StringComparison.OrdinalIgnoreCase);
        var first = Pick(doc.Questions![0]);
        var responses = await Task.WhenAll(Post(visitor, a + "/answers", first), Post(visitor, a + "/answers", first));
        Assert.All(responses, r => Assert.Equal(2, r.GetProperty("position").GetInt32()));
        Assert.Equal(Conflict, (await visitor.PostAsJsonAsync(a + "/answers", Pick(doc.Questions[0], 1))).StatusCode);
        Assert.Equal(Conflict, (await visitor.GetAsync(a + "/questions/" + first.QuestionId)).StatusCode);
        var last = Pick(doc.Questions[1], 1);
        await Post(visitor, a + "/answers", last);
        await Post(visitor, a + "/answers", last);
        var result = await Get(visitor, a + "/result");
        Assert.Equal(1000, result.GetProperty("points").GetInt32());
        Assert.Equal(1, result.GetProperty("correct").GetInt32());
        Assert.True(result.GetProperty("canRetry").GetBoolean());
        Assert.False(result.GetProperty("showBoard").GetBoolean());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("place").ValueKind);
        Assert.Equal(NotFound, (await owner.GetAsync(a + "/result")).StatusCode);
        Assert.Equal(OK, (await owner.GetAsync(a + "/report")).StatusCode);
        var stats = await Get(owner, path + "/statistics");
        Assert.Equal(1, stats.GetProperty("variants")[0].GetProperty("completions").GetInt32());
        Assert.Equal(0, (await Get(owner, path + "/leaderboard")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await Get(visitor, "/api/attempts/mine")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task FreeNavigationSupportsEditingAndTransferWithoutLeaks()
    {
        using var owner = await Member();
        using var user = await Member();
        var doc = await Document(2);
        var d = await Create(owner, doc);
        await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        (await owner.PutAsJsonAsync(path + "/rules", new CreateRun(new PlayRules(1, true, true, "never",
            false, false, false)))).EnsureSuccessStatusCode();
        var a = AttemptPath(await Start(user, d.Id));
        var second = doc.Questions![1];
        await Get(user, a + "/questions/" + second.Id);
        var saved = await Post(user, a + "/answers", Pick(second, 1));
        Assert.DoesNotContain("correct", saved.ToString(), StringComparison.OrdinalIgnoreCase);
        var warning = await Post(user, a + "/finish", new { });
        Assert.Single(warning.GetProperty("skipped").EnumerateArray());
        var oldTab = Guid.Parse(user.DefaultRequestHeaders.GetValues("X-Quiz-Tab").Single());
        var tab = Guid.NewGuid();
        SetTab(user, tab);
        Assert.Equal(Conflict, (await user.GetAsync(a + "/current")).StatusCode);
        var transfer = await Post(user, a + "/take-over", new { });
        Assert.Equal(2, transfer.GetProperty("epoch").GetInt32());
        SetTab(user, oldTab);
        var stale = await user.GetAsync(a + "/current");
        Assert.Equal(Conflict, stale.StatusCode);
        Assert.Equal(2, (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("epoch").GetInt32());
        Assert.Equal(Conflict, (await user.PostAsJsonAsync(a + "/finish", new { confirm = true })).StatusCode);
        SetTab(user, tab, 2);
        var current = (await Get(user, a + "/current")).GetProperty("question");
        Assert.Equal(1, current.GetProperty("revision").GetInt32());
        await Post(user, a + "/answers", Pick(second, 0, 1));
        Assert.Equal(Conflict, (await user.PostAsJsonAsync(a + "/answers", Pick(second, 1, 1))).StatusCode);
        await Post(user, a + "/finish", new { confirm = true });
        var result = await Get(user, a + "/result");
        Assert.Equal(1000, result.GetProperty("points").GetInt32());
        foreach (var key in new[] { "correct", "incorrect", "place", "details", "statistics" })
            Assert.Equal(JsonValueKind.Null, result.GetProperty(key).ValueKind);
        Assert.Equal(NotFound, (await user.GetAsync(path + "/leaderboard")).StatusCode);
        Assert.Equal(NotFound, (await user.GetAsync(path + "/statistics")).StatusCode);
        Assert.Equal(0, (await Get(user, path + "/rules")).GetProperty("remaining").GetInt32());
    }

    [Fact]
    public async Task InvitationsRotateAndExtraAttemptsKeepBestResult()
    {
        using var owner = await Member();
        using var visitor = await Visitor();
        var doc = await Document();
        var d = await Create(owner, doc);
        await Publish(owner, d, "private");
        var closed = await Run(owner, d.Id, new(AllowGuests: false));
        Assert.Equal(Unauthorized, (await visitor.PostAsJsonAsync("/api/runs/join",
            new { key = closed.GetProperty("key") })).StatusCode);
        var run = await Run(owner, d.Id, new(Reveal: "closed"));
        var path = "/api/runs/" + run.GetProperty("id");
        var a = AttemptPath(await ByCode(visitor, run));
        var rotated = await Post(owner, path + "/rotate-invitation", new { });
        Assert.Equal(NotFound, (await visitor.PostAsJsonAsync("/api/runs/join",
            new { key = run.GetProperty("key") })).StatusCode);
        await Post(visitor, a + "/answers", Pick(doc.Questions![0]));
        Assert.Equal(JsonValueKind.Null, (await Get(visitor, a + "/result")).GetProperty("details").ValueKind);
        var stats = await Get(owner, $"{Root}/{d.Id}/statistics");
        var participant = stats.GetProperty("participants").GetProperty("items")[0].GetProperty("id");
        var grant = $"{path}/participants/{participant}/extra-attempts";
        Assert.Equal(Unauthorized, (await visitor.PostAsJsonAsync(grant, new { count = 2 })).StatusCode);
        (await owner.PostAsJsonAsync(grant, new { count = 2 })).EnsureSuccessStatusCode();
        var join = await Post(visitor, "/api/runs/join", new { key = rotated.GetProperty("key") });
        Assert.Equal(2, join.GetProperty("remaining").GetInt32());
        var next = AttemptPath(await ByCode(visitor, rotated));
        await Post(visitor, next + "/answers", Pick(doc.Questions[0], 1));
        var board = await Get(visitor, path + "/leaderboard");
        Assert.Equal(1, board.GetProperty("total").GetInt32());
        Assert.Equal(1000, board.GetProperty("items")[0].GetProperty("points").GetInt32());
        await Post(owner, path + "/close", new { });
        Assert.Equal(JsonValueKind.Array, (await Get(visitor, a + "/result")).GetProperty("details").ValueKind);
        Assert.Equal(NotFound, (await visitor.PostAsJsonAsync("/api/runs/join",
            new { code = rotated.GetProperty("code") })).StatusCode);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(12)]
    public async Task AnonymousPollRequiresClosureAndMinimumParticipation(int count)
    {
        using var owner = await Member();
        var poll = Question("poll") with { Anonymous = true };
        var doc = (await Document()) with { Questions = [poll] };
        var d = await Create(owner, doc);
        var v = await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        (await owner.PutAsJsonAsync(path + "/rules", new CreateRun(new PlayRules(null, true, ShowStatistics: true))))
            .EnsureSuccessStatusCode();
        var stats = $"/api/runs/{v.VersionId}/statistics";
        using var visitor = await Visitor();
        var a = AttemptPath(await Start(visitor, d.Id));
        var vote = Pick(poll);
        Assert.Equal(BadRequest, (await visitor.PostAsJsonAsync(a + "/answers", vote with { Confirm = false })).StatusCode);
        await Post(visitor, a + "/answers", vote);
        await Post(visitor, a + "/answers", vote);
        Assert.Equal(Conflict, (await visitor.PostAsJsonAsync(a + "/answers", Pick(poll, 1, 1))).StatusCode);
        await Post(visitor, a + "/finish", new { });
        var before = await Get(visitor, a + "/result");
        Assert.True(before.GetProperty("thanks").GetBoolean());
        Assert.False(before.GetProperty("canRetry").GetBoolean());
        Assert.Equal(JsonValueKind.Null, before.GetProperty("points").ValueKind);
        Assert.Equal(JsonValueKind.Null, before.GetProperty("statistics").GetProperty("polls")[0].GetProperty("distribution").ValueKind);
        var stored = await DbContext.Attempts.SingleAsync(x => x.Scope == d.Id);
        Assert.DoesNotContain("selected", stored.State);
        Assert.True((await Get(visitor, path + "/rules")).GetProperty("votingClosed").GetBoolean());
        for (var i = 1; i < count; i++)
        {
            using var other = await Visitor();
            var test = AttemptPath(await Start(other, d.Id));
            await Post(other, test + "/answers", Pick(poll, 1));
            await Post(other, test + "/finish", new { });
        }
        var open = (await Get(owner, stats)).GetProperty("polls")[0];
        Assert.Equal(count, open.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, open.GetProperty("distribution").ValueKind);
        (await owner.PostAsJsonAsync($"{path}/polls/{poll.Id}/close", new { })).EnsureSuccessStatusCode();
        var distribution = (await Get(owner, stats)).GetProperty("polls")[0].GetProperty("distribution");
        if (count < 5) Assert.Equal(JsonValueKind.Null, distribution.ValueKind);
        else Assert.Equal(count - 1, distribution[1].GetProperty("votes").GetInt32());
        using var late = await Visitor();
        Assert.True((await Get(late, path + "/rules")).GetProperty("votingClosed").GetBoolean());
        Assert.Equal(count, await DbContext.Attempts.CountAsync(x => x.Scope == d.Id));
    }

    [Fact]
    public async Task TimerExpiresOnceAndCleanupPreservesBestAndLimits()
    {
        using var owner = await Member();
        using var user = await Member();
        var doc = await Document();
        var draft = await Create(owner, doc);
        await Publish(owner, draft);
        var path = $"{Root}/{draft.Id}";
        var a = AttemptPath(await Start(user, draft.Id));
        await Post(user, a + "/answers", Pick(doc.Questions![0], confirm: false));
        var past = DateTime.UtcNow.AddMinutes(-16);
        await DbContext.Attempts.Where(x => x.Scope == draft.Id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.StartedAt, past).SetProperty(x => x.QuestionStart, past)
            .SetProperty(x => x.LastSeen, past).SetProperty(x => x.NextCheck, past));
        await using var scope = Factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<PlayMaintenance>();
        await service.SettleDueAsync(default);
        await service.SettleDueAsync(default);
        Assert.Equal(Conflict, (await user.PostAsJsonAsync(a + "/answers", Pick(doc.Questions[0], 1, 1))).StatusCode);
        var result = await Get(user, a + "/result");
        Assert.Equal(1000, result.GetProperty("points").GetInt32());
        Assert.Equal(1, result.GetProperty("place").GetInt32());
        await DbContext.Attempts.Where(x => x.Scope == draft.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, past));
        Assert.Equal(NotFound, (await user.GetAsync(a + "/result")).StatusCode);
        await service.CleanupAsync(default);
        Assert.Equal(NotFound, (await user.GetAsync(a + "/result")).StatusCode);
        var summary = await DbContext.Participants.SingleAsync(x => x.Scope == draft.Id);
        Assert.Equal(1, summary.Completed);
        Assert.Equal(1, summary.Started);
        Assert.Equal(1, (await Get(user, path + "/leaderboard")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task PublicationDuringPlayPreservesOldAttemptAndComparesPercentAcrossVariants()
    {
        using var owner = await Member();
        using var one = await Member();
        using var two = await Member();
        var doc = await Document(2);
        var first = doc.Questions![0] with { Points = 900 };
        var second = doc.Questions[1] with { Points = 100 };
        doc = doc with { Questions = [first, second] };
        var d = await Create(owner, doc);
        var v = await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        (await owner.PutAsJsonAsync(path + "/rules", new CreateRun(new PlayRules(1)))).EnsureSuccessStatusCode();
        var old = AttemptPath(await Start(one, d.Id));
        await Post(one, old + "/answers", Pick(first));
        var changed = doc with { Questions = [first with { Points = 1600 }, second with { Points = 400 }] };
        var draft = await Read<DraftResult>(await Save(owner, d with { Revision = v.Revision }, changed));
        await Publish(owner, draft);
        await Post(one, old + "/answers", Pick(second, 1));
        Assert.Equal(90, (await Get(one, old + "/result")).GetProperty("percent").GetDecimal());
        Assert.Equal(1, (await Get(one, path + "/rules")).GetProperty("remaining").GetInt32());
        foreach (var member in new[] { one, two })
        {
            var next = AttemptPath(await Start(member, d.Id));
            await Post(member, next + "/answers", Pick(first));
            await Post(member, next + "/answers", Pick(second, 1));
        }
        var board = await Get(two, path + "/leaderboard");
        Assert.Equal(2, board.GetProperty("total").GetInt32());
        Assert.Equal(90, board.GetProperty("items")[0].GetProperty("percent").GetDecimal());
        Assert.Equal(80, board.GetProperty("items")[1].GetProperty("percent").GetDecimal());
        var stats = await Get(owner, path + "/statistics");
        Assert.Equal(2, stats.GetProperty("variants").GetArrayLength());
        var catalog = await Get(two, Root + "?search=" + doc.Title);
        Assert.Equal(2, catalog.GetProperty("items")[0].GetProperty("popularity").GetInt32());
    }

    [Fact]
    public async Task ActiveAttemptCanFinishFromTrashButNotOnAnotherDevice()
    {
        using var owner = await Member();
        using var other = Guest();
        var doc = await Document(2);
        var d = await Create(owner, doc);
        await Publish(owner, d);
        var state = await Start(Client, d.Id);
        var a = AttemptPath(state);
        await LoginOwnerAsync(other);
        await Get(other, $"{Root}/{d.Id}/rules");
        SetTab(other, Guid.Parse(Client.DefaultRequestHeaders.GetValues("X-Quiz-Tab").Single()));
        Assert.Equal(Conflict, (await other.GetAsync(a + "/current")).StatusCode);
        Assert.Equal(Conflict, (await other.PostAsJsonAsync(a + "/answers", Pick(doc.Questions![0]))).StatusCode);
        Assert.Equal(Conflict, (await other.PostAsJsonAsync(a + "/finish", new { confirm = true })).StatusCode);
        (await owner.DeleteAsync($"{Root}/{d.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(NotFound, (await other.GetAsync($"{Root}/{d.Id}/rules")).StatusCode);
        Assert.Equal(Conflict, (await owner.DeleteAsync($"{Root}/{d.Id}/permanent")).StatusCode);
        await Post(Client, a + "/answers", Pick(doc.Questions[0]));
        await Post(Client, a + "/answers", Pick(doc.Questions[1]));
        Assert.Equal(2000, (await Get(Client, a + "/result")).GetProperty("points").GetInt32());
        (await owner.DeleteAsync($"{Root}/{d.Id}/permanent")).EnsureSuccessStatusCode();
        Assert.Equal(NotFound, (await Client.GetAsync(a + "/result")).StatusCode);
        Assert.False(await DbContext.Participants.AnyAsync(p => p.Scope == d.Id));
    }

    [Fact]
    public async Task HeartbeatsRenewInactivityButLateSignalsNeverReviveAttempt()
    {
        using var owner = await Member();
        using var visitor = await Visitor();
        var doc = (await Document()) with { Defaults = new(Seconds: 0) };
        var draft = await Create(owner, doc);
        await Publish(owner, draft);
        var a = AttemptPath(await Start(visitor, draft.Id));
        var started = DateTime.UtcNow.AddMinutes(-40);
        var seen = DateTime.UtcNow.AddMinutes(-14);
        await DbContext.Attempts.Where(x => x.Scope == draft.Id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.StartedAt, started).SetProperty(x => x.QuestionStart, started)
            .SetProperty(x => x.LastSeen, seen).SetProperty(x => x.NextCheck, seen.AddMinutes(15)));
        await Post(visitor, a + "/heartbeat", new { });
        var after = await DbContext.Attempts.AsNoTracking().SingleAsync(x => x.Scope == draft.Id);
        Assert.Null(after.FinishedAt);
        Assert.True(after.LastSeen > seen);
        var lost = DateTime.UtcNow.AddMinutes(-16);
        await DbContext.Attempts.Where(x => x.Scope == draft.Id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.LastSeen, lost).SetProperty(x => x.NextCheck, lost.AddMinutes(15)));
        var expired = await Post(visitor, a + "/heartbeat", new { });
        Assert.Equal(lost.AddMinutes(15), expired.GetProperty("finishedAt").GetDateTime(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(Conflict, (await visitor.PostAsJsonAsync(a + "/answers", Pick(doc.Questions![0]))).StatusCode);
        Assert.Equal(0, (await Get(visitor, a + "/result")).GetProperty("points").GetInt32());
    }

    [Fact]
    public async Task ChangedPollGetsFreshVotesButOtherQuestionChangesDoNotResetIt()
    {
        using var owner = await Member();
        using var visitor = await Visitor();
        var poll = Question("poll") with { Anonymous = true };
        var doc = (await Document()) with { Questions = [poll, Question()] };
        var d = await Create(owner, doc);
        var v = await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        var a = AttemptPath(await Start(visitor, d.Id));
        await Post(visitor, a + "/answers", Pick(poll));
        await Post(visitor, a + "/answers", Pick(doc.Questions![1]));
        var updated = doc with { Defaults = new(Seconds: 42) };
        var draft = await Read<DraftResult>(await Save(owner, d with { Revision = v.Revision }, updated));
        var next = await Publish(owner, draft);
        Assert.Equal(1, (await Get(visitor, path + "/rules")).GetProperty("questionCount").GetInt32());
        var updatedPoll = updated with { Questions = [poll with { Text = "Different?" }, doc.Questions[1]] };
        draft = await Read<DraftResult>(await Save(owner, draft with { Revision = next.Revision }, updatedPoll));
        await Publish(owner, draft);
        Assert.Equal(2, (await Get(visitor, path + "/rules")).GetProperty("questionCount").GetInt32());
        var stats = await Get(owner, $"/api/runs/{v.VersionId}/statistics");
        Assert.True(stats.GetProperty("polls")[0].GetProperty("ended").GetBoolean());
        Assert.Equal(1, stats.GetProperty("polls")[0].GetProperty("total").GetInt32());
        Assert.Equal(3, (await Get(owner, path + "/runs")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task BlockingAccountAllowsOnlyExistingAttemptToFinish()
    {
        using var owner = await Member();
        using var player = await Member();
        var d = await Create(owner, await Document(2));
        await Publish(owner, d);
        var a = AttemptPath(await Start(player, d.Id));
        var p = await DbContext.Participants.SingleAsync(x => x.Scope == d.Id);
        var target = "/api/admin/users/" + p.PlayerId;
        Assert.Equal(Conflict, (await Client.DeleteAsync(target)).StatusCode);
        (await Client.PostAsJsonAsync(target + "/block", new { days = 1, reason = "Test", includeQuizzes = false }))
            .EnsureSuccessStatusCode();
        await RefreshCsrfAsync(player);
        await Post(player, a + "/answers", Pick(d.Document.Questions![0]));
        await Post(player, a + "/answers", Pick(d.Document.Questions[1]));
        var summary = await DbContext.Participants.AsNoTracking().SingleAsync(x => x.Id == p.Id);
        Assert.Equal(2000, summary.Points);
        Assert.Equal(NotFound, (await player.GetAsync(a + "/current")).StatusCode);
        Assert.Equal(Unauthorized, (await player.GetAsync(Root + "/mine")).StatusCode);
    }

    [Fact]
    public async Task ManualCutoffScoresDraftAndGraceAllowsCurrentPlayersOnly()
    {
        using var owner = await Member();
        using var visitor = await Visitor();
        var d = await Create(owner, await Document());
        await Publish(owner, d);
        foreach (var grace in new[] { true, false })
        {
            var run = await Run(owner, d.Id, new(Game: true, AllowFinish: grace));
            var path = "/api/runs/" + run.GetProperty("id");
            var a = AttemptPath(await ByCode(visitor, run));
            await Post(visitor, a + "/answers", Pick(d.Document.Questions![0], confirm: false));
            await Post(owner, path + "/close", new { });
            Assert.Equal(NotFound, (await visitor.PostAsJsonAsync("/api/runs/join",
                new { key = run.GetProperty("key") })).StatusCode);
            var current = await Get(visitor, a + "/current");
            if (grace)
            {
                Assert.Equal(JsonValueKind.Null, current.GetProperty("finishedAt").ValueKind);
                await Post(visitor, a + "/answers", Pick(d.Document.Questions[0], revision: 1));
            }
            else
            {
                Assert.Equal(JsonValueKind.String, current.GetProperty("finishedAt").ValueKind);
                Assert.Equal(500, (await Get(visitor, a + "/result")).GetProperty("points").GetInt32());
            }
        }
    }

    [Fact]
    public async Task SharedRankingBreaksEqualPercentByAverageTimeAfterDetailCleanup()
    {
        using var owner = await Member();
        using var one = await Member();
        using var two = await Member();
        var doc = await Document(10);
        var d = await Create(owner, doc);
        var v = await Publish(owner, d);
        var a = AttemptPath(await Start(one, d.Id));
        await Post(one, a + "/finish", new { confirm = true });
        var more = await Document(20);
        var changed = await Read<DraftResult>(await Save(owner, d with { Revision = v.Revision }, more));
        await Publish(owner, changed);
        var b = AttemptPath(await Start(two, d.Id));
        await Post(two, b + "/finish", new { confirm = true });
        await DbContext.Participants.Where(p => p.Scope == d.Id).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.DurationTicks, p => p.Graded == 10 ? 1200000000L : 1800000000L)
            .SetProperty(p => p.Points, p => p.Maximum * 9 / 10));
        var path = $"{Root}/{d.Id}/leaderboard";
        var before = await Get(owner, path);
        Assert.Equal(2, before.GetProperty("items")[0].GetProperty("variant").GetInt32());
        Assert.Equal(9000, before.GetProperty("items")[0].GetProperty("averageMs").GetInt32());
        await DbContext.Attempts.Where(a => a.Scope == d.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ExpiresAt, DateTime.UtcNow.AddDays(-1)));
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PlayMaintenance>().CleanupAsync(default);
        Assert.Equal(before.ToString(), (await Get(owner, path)).ToString());
        Assert.False(await DbContext.Attempts.AnyAsync(x => x.Scope == d.Id));
        Assert.Null((await DbContext.QuizVersions.SingleAsync(x => x.Id == v.VersionId)).Payload);
    }

    [Fact]
    public async Task ReportsAreScopedAndDurationReflectsMode()
    {
        using var owner = await Member();
        using var user = await Member();
        var doc = (await Document()) with { Defaults = new(Seconds: 61) };
        var d = await Create(owner, doc);
        var v = await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        var search = Root + "?search=" + doc.Title;
        Assert.Equal(1, (await Get(user, search + "&minMinutes=2&maxMinutes=2")).GetProperty("total").GetInt32());
        (await owner.PutAsJsonAsync(path + "/rules", new CreateRun(new PlayRules(Free: true, ShowStatistics: true))))
            .EnsureSuccessStatusCode();
        Assert.Equal(1, (await Get(user, search + "&untimed=true")).GetProperty("total").GetInt32());
        var a = AttemptPath(await Start(user, d.Id));
        await Post(user, a + "/answers", Pick(doc.Questions![0]));
        await Post(user, a + "/finish", new { });
        var result = await Get(user, a + "/result");
        var stats = result.GetProperty("statistics");
        Assert.Equal(doc.Title, result.GetProperty("quizTitle").GetString());
        Assert.False(result.GetProperty("canRetry").GetBoolean());
        Assert.Equal(doc.Questions![0].Text, stats.GetProperty("labels")[0].GetProperty("text").GetString());
        Assert.DoesNotContain("correct", stats.GetProperty("labels").ToString(), StringComparison.OrdinalIgnoreCase);
        var catalogStats = await Get(owner, path + "/statistics?runId=" + v.VersionId);
        Assert.Equal(1, catalogStats.GetProperty("participants").GetProperty("total").GetInt32());
        Assert.Equal(v.Variant, (await Get(owner, path + "/runs")).GetProperty("items")[0].GetProperty("variant").GetInt32());
        Assert.Equal(1, stats.GetProperty("questions")[0].GetProperty("correct").GetInt32());
        Assert.Equal(1, stats.GetProperty("choices")[0].GetProperty("votes").GetInt32());
        Assert.Equal(NotFound, (await user.GetAsync($"/api/runs/{v.VersionId}/statistics")).StatusCode);
        var run = await Run(owner, d.Id, new());
        await ByCode(user, run);
        Assert.Equal(0, (await Get(user, path + "/rules")).GetProperty("remaining").GetInt32());
    }

    [Fact]
    public async Task UnchangedPublicationRetainsLimitAndClosedInvitationCannotStart()
    {
        using var owner = await Member();
        using var player = await Visitor();
        var doc = await Document();
        var d = await Create(owner, doc);
        var v = await Publish(owner, d);
        var path = $"{Root}/{d.Id}";
        (await owner.PutAsJsonAsync(path + "/rules", new CreateRun(new PlayRules(1)))).EnsureSuccessStatusCode();
        var a = AttemptPath(await Start(player, d.Id));
        await Post(player, a + "/answers", Pick(doc.Questions![0]));
        var draft = await Read<DraftResult>(await Save(owner, d with { Revision = v.Revision }, doc with { Title = "Renamed" }));
        var renamed = await Publish(owner, draft);
        var tab = Guid.NewGuid();
        Assert.Equal(Conflict, (await player.PostAsJsonAsync(path + "/attempts",
            new StartInput(Guid.NewGuid(), tab, renamed.VersionId))).StatusCode);
        var run = await Run(owner, d.Id, new());
        var join = await Post(player, "/api/runs/join", new { key = run.GetProperty("key") });
        var uri = "/api/runs/" + join.GetProperty("runId");
        await Post(owner, uri + "/close", new { });
        Assert.Equal(NotFound, (await player.PostAsJsonAsync(uri + "/attempts",
            new StartInput(Guid.NewGuid(), tab, renamed.VersionId, join.GetProperty("key").GetGuid()))).StatusCode);
        Assert.Equal(1, await DbContext.Participants.CountAsync(p => p.QuizId == new QuizId(d.Id)));
    }

    [Fact]
    public async Task PrivateInvitationServesOnlyCurrentMediaAndAcceptsOneConcurrentFinalAnswer()
    {
        using var owner = await Member();
        using var guest = await Visitor();
        var image = await Upload(owner);
        var first = Question() with { Image = new(image) };
        var second = Question();
        var doc = (await Document()) with { Questions = [first, second] };
        var draft = await Create(owner, doc);
        await Publish(owner, draft, "private");
        var run = await Run(owner, draft.Id, new(Reveal: "question"));
        var path = AttemptPath(await ByCode(guest, run));
        var url = $"{path}/media/{image}";
        using var file = await guest.GetAsync(url);
        Assert.Equal(OK, file.StatusCode);
        var tag = file.Headers.ETag!.ToString();
        Assert.Equal(NotModified, (await ConditionalGet(guest, url, tag)).StatusCode);
        Assert.Equal(Unauthorized, (await guest.GetAsync($"/api/media/{image}")).StatusCode);
        Assert.Equal(Unauthorized, (await guest.GetAsync($"{Root}/{draft.Id}/draft")).StatusCode);
        var next = await Post(guest, path + "/answers", Pick(first));
        Assert.Equal(first.Id, next.GetProperty("feedback").GetProperty("questionId").GetGuid());
        Assert.Equal(NotFound, (await guest.GetAsync($"{path}/media/{image}")).StatusCode);
        Assert.Equal(NotFound, (await ConditionalGet(guest, url, tag)).StatusCode);
        var requests = Enumerable.Range(0, 5).Select(_ => guest.PostAsJsonAsync(path + "/answers", Pick(second)));
        var responses = await Task.WhenAll(requests);
        Assert.Single(responses, r => r.StatusCode == OK);
        Assert.Equal(4, responses.Count(r => r.StatusCode == Conflict));
        var p = await DbContext.Participants.SingleAsync(p => p.Scope == run.GetProperty("id").GetGuid());
        Assert.Equal(1, p.Completed);
        Assert.Equal(2000, p.Points);
    }

    [Fact]
    public async Task DeadlineAndQuestionTimeoutDoNotDependOnBackgroundPolling()
    {
        using var owner = await Member();
        using var guest = await Visitor();
        var doc = (await Document(2)) with { Defaults = new(Seconds: 30, TotalSeconds: 120) };
        var draft = await Create(owner, doc);
        await Publish(owner, draft);
        var state = await Start(guest, draft.Id);
        var a = AttemptPath(state);
        var past = DateTime.UtcNow.AddSeconds(-31);
        await DbContext.Attempts.Where(t => t.Scope == draft.Id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.QuestionStart, past).SetProperty(t => t.StartedAt, past));
        Assert.Equal(Conflict, (await guest.PostAsJsonAsync(a + "/answers", Pick(doc.Questions![0]))).StatusCode);
        var current = await Get(guest, a + "/current");
        Assert.Equal(2, current.GetProperty("position").GetInt32());
        Assert.Equal(state.GetProperty("deadlineUtc").GetDateTime(), current.GetProperty("deadlineUtc").GetDateTime(),
            TimeSpan.FromMilliseconds(1));
        await DbContext.Attempts.Where(t => t.Scope == draft.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(t => t.Deadline, DateTime.UtcNow.AddMilliseconds(-10)));
        Assert.Equal(Conflict, (await guest.PostAsJsonAsync(a + "/answers", Pick(doc.Questions[1]))).StatusCode);
        Assert.Equal(0, (await Get(guest, a + "/result")).GetProperty("points").GetInt32());
    }
}
