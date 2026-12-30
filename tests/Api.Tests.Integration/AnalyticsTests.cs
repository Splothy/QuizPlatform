using Application.Administration;
using Infrastructure.Administration;
using Infrastructure.Play;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class AnalyticsTests(IntegrationTestWebFactory factory) : PlayApiTest(factory)
{
    private const string Path = "/api/admin/analytics";

    [Fact]
    public async Task AccessAndCalendarBoundariesAreEnforced()
    {
        using var guest = Guest();
        using var member = await Member();
        foreach (var path in new[] { Path, Path + "/online" })
        {
            Assert.Equal(Unauthorized, (await guest.GetAsync(path)).StatusCode);
            Assert.Equal(Forbidden, (await member.GetAsync(path)).StatusCode);
        }
        foreach (var query in new[] { "period=other", "from=2026-01-01", "from=2025-01-01&to=2026-07-20",
                     "from=2026-04-02&to=2026-04-01", "period=today&to=2025-02-01", "period=custom" })
            Assert.Equal(BadRequest, (await Client.GetAsync(Path + "?" + query)).StatusCode);
        var online = await Read<OnlinePlayers>(await Client.GetAsync(Path + "/online"));
        Assert.Equal(0, online.Players);
        var report = await Read<AnalyticsReport>(await Client.GetAsync(Path + "?period=30d"));
        Assert.Equal(30, report.Daily.Length);
        Assert.Equal(report.Current.From.AddDays(-1), report.Previous.To);
        Assert.Equal(report.Current.From.AddDays(-30), report.Previous.From);
    }

    [Fact]
    public async Task UniqueParticipantsRollupsAndQuizErasureAgreeAcrossCleanup()
    {
        using var author = await Member();
        using var player = await Member();
        using var guest = await Visitor();
        var doc = await Document();
        var draft = await Create(author, doc);
        await Publish(author, draft);
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        async Task Finish(HttpClient client, int choice)
        {
            var attempt = AttemptPath(await Start(client, draft.Id));
            await Post(client, attempt + "/answers", Pick(doc.Questions![0], choice));
        }
        await Finish(player, 0);
        await Finish(player, 1);
        await Finish(guest, 0);
        var user = await DbContext.Participants.AsNoTracking().SingleAsync(p => p.Scope == draft.Id && !p.Guest);
        var first = await DbContext.Attempts.AsNoTracking().SingleAsync(a => a.ParticipantId == user.Id && !a.Repeat);
        var yesterday = now.Date.AddDays(-1);
        await DbContext.Attempts.Where(a => a.Id == first.Id).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.StartedAt, yesterday).SetProperty(a => a.FinishedAt, yesterday.AddSeconds(12)));
        await DbContext.Participants.Where(p => p.Id == user.Id).ExecuteUpdateAsync(s =>
            s.SetProperty(p => p.ActiveDays, new[] { today.AddDays(-1), today }));

        var range = $"{Path}?from={today.AddDays(-1):yyyy-MM-dd}&to={today:yyyy-MM-dd}";
        var before = await Read<AnalyticsReport>(await Client.GetAsync(range));
        Assert.Equal(2, before.Daily.Length);
        Assert.All(before.Daily, d => Assert.Equal(1, d.Metrics.ActiveUsers));
        var totals = before.Current.Metrics;
        Assert.Equal(1, totals.ActiveUsers);
        Assert.Equal(1, totals.Guests);
        Assert.Equal(50d, totals.GuestPercent);
        Assert.Equal(3, totals.Started);
        Assert.Equal(3, totals.Completed);
        Assert.Equal(1, totals.RepeatAttempts);
        Assert.Equal(66.67, totals.AverageScorePercent);
        Assert.Equal(2, Assert.Single(before.PopularQuizzes).Players);
        Assert.Equal(2, before.PopularCategories.Length);
        Assert.All(before.PopularCategories, c => Assert.Equal(2, c.Players));
        Assert.Equal(1, before.Inventory.QuestionTypes["single"]);
        Assert.Equal(1, before.Inventory.WeeklyActive);

        await using var scope = Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var cleanup = services.GetRequiredService<PlayMaintenance>();
        await using var other = Factory.Services.CreateAsyncScope();
        await Task.WhenAll(cleanup.CleanupAsync(default, 1),
            other.ServiceProvider.GetRequiredService<PlayMaintenance>().CleanupAsync(default, 1));
        await cleanup.CleanupAsync(default);
        var rows = await DbContext.DailyStatistics.Where(x => x.QuizId == new Domain.Quizzes.QuizId(draft.Id)).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(3, rows.Sum(x => x.Completed));
        await DbContext.Attempts.Where(a => a.Scope == draft.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ExpiresAt, yesterday));
        await cleanup.CleanupAsync(default);
        Assert.False(await DbContext.Attempts.AnyAsync(a => a.Scope == draft.Id));
        services.GetRequiredService<AnalyticsCache>().Invalidate();
        var after = await Read<AnalyticsReport>(await Client.GetAsync(range));
        Assert.Equal(totals, after.Current.Metrics);
        Assert.Equal(after.GeneratedAt, (await Read<AnalyticsReport>(await Client.GetAsync(range))).GeneratedAt);

        (await author.DeleteAsync($"{Root}/{draft.Id}")).EnsureSuccessStatusCode();
        (await author.DeleteAsync($"{Root}/{draft.Id}/permanent")).EnsureSuccessStatusCode();
        Assert.False(await DbContext.DailyStatistics.AnyAsync());
        var purged = await Read<AnalyticsReport>(await Client.GetAsync(range));
        Assert.Empty(purged.PopularQuizzes);
        Assert.Equal(0, purged.Current.Metrics.Started);
        Assert.Equal(0, purged.Current.Metrics.ActiveUsers);
    }
}
