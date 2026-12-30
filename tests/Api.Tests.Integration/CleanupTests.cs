using System.Net.Http.Json;
using System.Text.Json;
using Domain.Administration;
using Domain.Quizzes;
using Domain.Quizzes.Live;
using Domain.Quizzes.Play;
using Infrastructure.Administration;
using Infrastructure.Identity;
using Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using Xunit.Abstractions;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class CleanupTests(IntegrationTestWebFactory factory, ITestOutputHelper output) : QuizApiTest(factory)
{
    private const string Trigger = "/api/internal/cleanup";
    private static readonly Guid Owner = AccountsConfiguration.OwnerId;

    private async Task<CleanupResult> Run(CancellationToken token = default, bool catchUp = false)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdaptiveCleanup>().RunAsync(token, catchUp);
    }

    private async Task Expire(Guid id)
        => await DbContext.MediaAssets.Where(a => a.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.UnusedSince, DateTime.UtcNow.AddDays(-2)));

    [Fact]
    public async Task Backlog_drains_across_batches_without_removing_active_sessions_or_recently_read_notices()
    {
        using var author = await Member();
        await Create(author, await Document());
        var now = DateTime.UtcNow;
        var expired = Enumerable.Range(0, 27).Select(i => UserNotice.New(Owner, "Expired", now.AddDays(-31 - i))).ToArray();
        var unread = UserNotice.New(Owner, "Unread", now.AddDays(-29));
        var read = UserNotice.New(Owner, "Read", now.AddDays(-31));
        var oldRead = UserNotice.New(Owner, "Old read", now.AddDays(-10));
        var log = new AuditEntry { ActorId = Owner, Action = "moderation", CreatedAt = now.AddDays(-70) };
        var session = new AccountSession { AccountId = Owner, SecurityStamp = "test", ExpiresAt = now.AddMinutes(-1) };
        DbContext.Notices.AddRange(expired);
        DbContext.AddRange(read, unread, oldRead, log, session);
        await DbContext.SaveChangesAsync();
        await DbContext.Notices.Where(n => n.Id == read.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(n => n.ReadAt, now.AddDays(-2)).SetProperty(n => n.ExpiresAt, now.AddDays(5)));
        await DbContext.Notices.Where(n => n.Id == oldRead.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(n => n.ReadAt, now.AddDays(-8)).SetProperty(n => n.ExpiresAt, now.AddDays(-1)));
        var result = await Run();
        Assert.Equal(CleanupMode.Busy, result.Mode);
        Assert.True(result.Batches >= 3);
        Assert.False(result.Deferred);
        Assert.False(await DbContext.Sessions.AnyAsync(s => s.Id == session.Id));
        Assert.True(await DbContext.AuditEntries.AnyAsync(e => e.Id == log.Id));
        Assert.True(await DbContext.Notices.AnyAsync(n => n.Id == read.Id));
        Assert.True(await DbContext.Notices.AnyAsync(n => n.Id == unread.Id));
        Assert.False(await DbContext.Notices.AnyAsync(n => n.Id == oldRead.Id || n.Message == "Expired"));
        Assert.Equal(OK, (await Client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(0, (await Run()).Processed);
    }

    [Fact]
    public async Task Scheduler_requires_a_separate_secret_and_does_not_overlap_manual_or_automatic_file_deletion()
    {
        using var guest = Guest();
        Assert.Equal(Unauthorized, (await Client.PostAsync(Trigger, null)).StatusCode);
        guest.DefaultRequestHeaders.Add("X-Cleanup-Secret", "invalid");
        Assert.Equal(Unauthorized, (await guest.PostAsync(Trigger, null)).StatusCode);
        guest.DefaultRequestHeaders.Remove("X-Cleanup-Secret");
        guest.DefaultRequestHeaders.Add("X-Cleanup-Secret", Factory.CleanupSecret);
        using var author = await Member();
        var id = await Upload(author);
        await Expire(id);
        var store = Factory.Services.GetRequiredService<TestMediaStore>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        store.BeforeDelete = () =>
        {
            Interlocked.Increment(ref calls);
            started.TrySetResult();
            return resume.Task;
        };
        try
        {
            Assert.Equal(Accepted, (await guest.PostAsync(Trigger, null)).StatusCode);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal(Conflict, (await guest.PostAsync(Trigger, null)).StatusCode);
            Assert.Equal(CleanupMode.AlreadyRunning, (await Run()).Mode);
            Assert.Equal(Conflict, (await author.DeleteAsync("/api/media/" + id)).StatusCode);
            Assert.Equal(1, calls);
        }
        finally
        {
            store.BeforeDelete = null;
            resume.TrySetResult();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while ((await Run(timeout.Token)).Mode == CleanupMode.AlreadyRunning)
            await Task.Delay(50, timeout.Token);
        Assert.False(await DbContext.MediaAssets.AnyAsync(a => a.Id == id));
    }

    [Fact]
    public async Task Live_game_defers_heavy_work_and_eligibility_is_checked_again_before_deleting_files()
    {
        using var host = await Member();
        var d = await Create(host, await Document());
        await Publish(host, d, "private");
        var run = await Read<JsonElement>(await host.PostAsJsonAsync($"{Root}/{d.Id}/runs", new { live = new { } }));
        var room = run.GetProperty("run").GetProperty("id").GetGuid();
        var expired = await Create(host, await Document());
        await DbContext.Quizzes.Where(q => q.Id == new QuizId(expired.Id)).ExecuteUpdateAsync(s =>
            s.SetProperty(q => q.DeletedAt, DateTime.UtcNow.AddDays(-2)));
        var id = await Upload(host);
        await Expire(id);
        var pass = await Run();
        Assert.Equal(CleanupMode.Live, pass.Mode);
        Assert.True(pass.Deferred);
        Assert.True(await DbContext.Quizzes.AnyAsync(q => q.Id == new QuizId(expired.Id)));
        Assert.True(await DbContext.MediaAssets.AnyAsync(a => a.Id == id));
        await Create(host, (await Document()) with { Cover = new(id) });
        Assert.True((await Run(catchUp: true)).Deferred);
        Assert.False(await DbContext.Quizzes.AnyAsync(q => q.Id == new QuizId(expired.Id)));
        Assert.True(await DbContext.LiveRooms.AnyAsync(r => r.Id == room && r.EndedAt == null));
        (await Client.PostAsJsonAsync($"/api/admin/runs/{room}/stop", new { })).EnsureSuccessStatusCode();
        Assert.False((await Run()).Deferred);
        Assert.False(await DbContext.Quizzes.AnyAsync(q => q.Id == new QuizId(expired.Id)));
        Assert.Equal(OK, (await host.GetAsync("/api/media/" + id)).StatusCode);
    }

    [Fact]
    public async Task Interrupted_cleanup_and_failed_storage_are_retried_without_freeing_quota_early()
    {
        using var member = await Member();
        var id = await Upload(member);
        await Expire(id);
        await DbContext.Database.ExecuteSqlRawAsync(
            "UPDATE cleanup_leases SET owner = gen_random_uuid(), until = now() - interval '1 minute'");
        var store = Factory.Services.GetRequiredService<TestMediaStore>();
        store.FailDelete = true;
        try { Assert.True((await Run()).Deferred); }
        finally { store.FailDelete = false; }
        Assert.True(await DbContext.MediaAssets.AnyAsync(a => a.Id == id && a.Deleting && a.SizeBytes > 0));
        await DbContext.MediaAssets.Where(a => a.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.DeleteLeaseUntil, DateTime.UtcNow.AddSeconds(-1)));
        await Run();
        Assert.False(await DbContext.MediaAssets.AnyAsync(a => a.Id == id));
    }

    [Fact]
    public async Task Reading_a_notice_while_a_cleanup_pass_starts_keeps_the_new_deadline()
    {
        var now = DateTime.UtcNow;
        var notice = UserNotice.New(Owner, "At boundary", now.AddDays(-30).AddSeconds(-1));
        DbContext.Notices.Add(notice);
        await DbContext.SaveChangesAsync();
        await using var tx = await DbContext.Database.BeginTransactionAsync();
        await DbContext.Notices.Where(n => n.Id == notice.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(n => n.ReadAt, now.AddSeconds(-2)).SetProperty(n => n.ExpiresAt, now.AddDays(7).AddSeconds(-2)));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await Run(timeout.Token);
        await tx.CommitAsync();
        await Run(timeout.Token);
        Assert.True(await DbContext.Notices.AnyAsync(n => n.Id == notice.Id && n.ExpiresAt > now));
    }

    [Fact]
    public async Task Live_catch_up_bounds_each_pass_and_skips_locked_and_unexpired_attempts()
    {
        using var host = await Member();
        var draft = await Create(host, await Document());
        var version = await Publish(host, draft, "private");
        var quiz = new QuizId(draft.Id);
        var run = await Read<JsonElement>(await host.PostAsJsonAsync($"{Root}/{draft.Id}/runs", new { rules = new { } }));
        var id = run.GetProperty("run").GetProperty("id").GetGuid();
        var player = new Participant
        {
            QuizId = quiz, PlayerId = Guid.NewGuid(), Scope = id, Variant = version.Variant,
            Name = "One", PrivateName = "Player", Maximum = 1000, Started = 13, Completed = 13
        };
        var now = DateTime.UtcNow;
        var attempts = Enumerable.Range(0, 13).Select(i => new Attempt
        {
            RunId = id, Scope = id, PlayerId = player.PlayerId, ParticipantId = player.Id, Rules = new(),
            StartedAt = now.AddDays(-32).AddMinutes(i), FinishedAt = now.AddDays(-32).AddMinutes(i + 1),
            ExpiresAt = i == 12 ? now.AddDays(1) : now.AddDays(-2).AddMinutes(i),
            RequestId = Guid.NewGuid(), State = "[]", Points = 500, Repeat = i > 0
        }).ToArray();
        DbContext.Add(player);
        DbContext.AddRange(attempts);
        await DbContext.SaveChangesAsync();

        var lobby = await Read<JsonElement>(await host.PostAsJsonAsync($"{Root}/{draft.Id}/runs", new { live = new { } }));
        var activeId = lobby.GetProperty("run").GetProperty("id").GetGuid();
        var pending = DbContext.Attempts.Where(a => a.RunId == id && !a.Summarized);
        await using (var tx = await DbContext.Database.BeginTransactionAsync())
        {
            await DbContext.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM attempts WHERE id = {attempts[0].Id} FOR UPDATE");
            Assert.Equal(CleanupMode.Live, (await Run(catchUp: true)).Mode);
            Assert.Equal(3, await pending.CountAsync());
            await Run(catchUp: true);
            Assert.Equal(2, await pending.CountAsync());
            Assert.True(await pending.AnyAsync(a => a.Id == attempts[0].Id));
            await tx.CommitAsync();
        }
        await Run(catchUp: true);
        Assert.Equal(attempts[12].Id, await pending.Select(a => a.Id).SingleAsync());
        var totals = DbContext.DailyStatistics.Where(s => s.QuizId == quiz);
        Assert.Equal(12, await totals.SumAsync(s => s.Completed));
        Assert.Equal(11, await totals.SumAsync(s => s.Repeats));
        (await Client.PostAsJsonAsync($"/api/admin/runs/{activeId}/stop", new { })).EnsureSuccessStatusCode();
        await Run();
        Assert.Equal(13, await totals.SumAsync(s => s.Completed));
        Assert.True(await DbContext.Attempts.AnyAsync(a => a.RunId == id && a.Summarized));
    }

    [Fact]
    public async Task Expired_game_drops_seats_and_attempt_details_before_purging_summary_with_its_quiz()
    {
        using var host = await Member();
        var image = await Upload(host);
        var draft = await Create(host, (await Document()) with { Cover = new(image) });
        var version = await Publish(host, draft, "private");
        var quizId = new QuizId(draft.Id);
        var run = await Read<JsonElement>(await host.PostAsJsonAsync($"{Root}/{draft.Id}/runs", new { live = new { } }));
        var id = run.GetProperty("run").GetProperty("id").GetGuid();
        var end = DateTime.UtcNow.AddDays(-31);
        var deadline = end.AddDays(30);
        await DbContext.LiveRooms.Where(r => r.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.EndedAt, end).SetProperty(r => r.NextCheck, (DateTime?)null)
            .SetProperty(r => r.Phase, Phase.Finished));
        await DbContext.PlayRuns.Where(r => r.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.ClosesAt, end).SetProperty(r => r.DetailsUntil, deadline));
        var seat = new LiveSeat { Name = "One", PrivateName = "One Player", PlayerId = Guid.NewGuid(),
            RunId = id, JoinedAt = end, ReachedAt = end };
        var summary = new Participant
        {
            QuizId = quizId, PlayerId = seat.PlayerId, Scope = id, Variant = version.Variant, Name = seat.Name,
            PrivateName = seat.PrivateName, Points = 1000, Maximum = 1000, Started = 1, Completed = 1, Graded = 1, LivePlace = 1
        };
        var attempt = new Attempt
        {
            RunId = id, Scope = id, PlayerId = seat.PlayerId, ParticipantId = summary.Id, Rules = new(),
            StartedAt = end.AddMinutes(-1), FinishedAt = end, LastSeen = end, ExpiresAt = deadline,
            RequestId = seat.Id, State = "[]", Points = 1000
        };
        DbContext.AddRange(seat, summary, attempt);
        await DbContext.SaveChangesAsync();
        var report = $"/api/attempts/{attempt.Id}/report";
        Assert.Equal(NotFound, (await host.GetAsync(report)).StatusCode);

        // Simulate the small catch-up pass during another game, then let the backlog drain.
        using var other = await Member();
        var live = await Create(other, await Document());
        await Publish(other, live, "private");
        var lobby = await Read<JsonElement>(await other.PostAsJsonAsync($"{Root}/{live.Id}/runs", new { live = new { } }));
        var activeId = lobby.GetProperty("run").GetProperty("id").GetGuid();
        var urgent = DateTime.UtcNow.AddSeconds(3);
        await DbContext.LiveRooms.Where(r => r.Id == activeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.Deadline, urgent));
        Assert.True((await Run(catchUp: true)).Deferred);
        Assert.True(await DbContext.Attempts.AnyAsync(a => a.RunId == id && !a.Summarized));
        await DbContext.LiveRooms.Where(r => r.Id == activeId).ExecuteUpdateAsync(s => s.SetProperty(r => r.Deadline, (DateTime?)null));
        for (var i = 0; i < 3; i++)
        {
            var pass = await Run(catchUp: true);
            Assert.Equal(CleanupMode.Live, pass.Mode);
            Assert.True(pass.Deferred);
            Assert.Equal(NotFound, (await host.GetAsync(report)).StatusCode);
        }
        var pending = await DbContext.Attempts.CountAsync(a => a.RunId == id && !a.Summarized);
        output.WriteLine($"AUDIT unsummarizedAfterThreeLivePasses={pending}");
        Assert.Equal(0, pending);
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == id));
        Assert.True(await DbContext.DailyStatistics.AnyAsync(s => s.QuizId == quizId && s.Completed == 1));
        (await Client.PostAsJsonAsync($"/api/admin/runs/{activeId}/stop", new { })).EnsureSuccessStatusCode();
        await Run();
        Assert.Equal(1, await DbContext.DailyStatistics.Where(s => s.QuizId == quizId).SumAsync(s => s.Completed));
        Assert.False(await DbContext.LiveRooms.AnyAsync(r => r.Id == id));
        Assert.False(await DbContext.LiveSeats.AnyAsync(s => s.RunId == id));
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.RunId == id));
        Assert.True(await DbContext.Participants.AnyAsync(p => p.Scope == id && p.Points == 1000));
        Assert.True(await DbContext.MediaAssets.AnyAsync(a => a.Id == image));
        await DbContext.Quizzes.Where(q => q.Id == quizId)
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.DeletedAt, DateTime.UtcNow.AddHours(-25)));
        Assert.Equal(NotFound, (await host.GetAsync($"/api/runs/{id}/leaderboard")).StatusCode);
        await Run();
        Assert.False(await DbContext.Participants.AnyAsync(p => p.Scope == id));
        Assert.False(await DbContext.PlayRuns.AnyAsync(r => r.Id == id));
        Assert.False(await DbContext.MediaAssets.AnyAsync(a => a.Id == image));
    }
}
