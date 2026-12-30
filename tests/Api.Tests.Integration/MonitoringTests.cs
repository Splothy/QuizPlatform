using System.Net.Http.Json;
using Api.Modules;
using Application.Administration;
using Infrastructure.Administration;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class MonitoringTests(IntegrationTestWebFactory factory) : QuizApiTest(factory)
{
    private const string Path = "/api/admin/monitoring";

    [Fact]
    public async Task ReportRequiresOwnerAndContainsOnlyAggregates()
    {
        using var guest = Guest();
        using var member = await Member();
        var counters = Factory.Services.GetRequiredService<TechnicalCounters>();
        var before = counters.Today();
        Assert.Equal(Unauthorized, (await guest.GetAsync(Path + "?code=private-invitation")).StatusCode);
        Assert.Equal(Forbidden, (await member.GetAsync(Path)).StatusCode);
        counters.Cleanup(new(CleanupMode.Busy, 2, 4, true), TimeSpan.FromMilliseconds(120));
        counters.EmailSent();
        Factory.Services.GetRequiredService<RuntimeSampler>().Sample();
        var response = await Client.GetAsync(Path);
        var report = await Read<MonitoringReport>(response);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        var body = await response.Content.ReadAsStringAsync();
        foreach (var value in new[] { "owner@example.test", "private-invitation", before.Id.ToString(), "__Host-", "password" })
            Assert.DoesNotContain(value, body, StringComparison.OrdinalIgnoreCase);
        Assert.True(report.Api.ClientErrors >= before.ClientErrors + 2);
        Assert.True(report.Api.Requests >= before.Requests + 2);
        Assert.True(report.Api.MaxMilliseconds >= report.Api.AverageMilliseconds);
        Assert.True(report.Runtime.WorkingSetBytes.Value > 0);
        Assert.True(report.Runtime.PeakWorkingSetBytes >= report.Runtime.WorkingSetBytes.Value);
        Assert.Equal(0, report.Runtime.ImagesWaiting);
        Assert.Equal(0, report.Runtime.ImagesProcessing);
        Assert.Equal(0, report.Runtime.OpenLiveTransports);
        Assert.Equal(0, report.Runtime.CachedRooms);
        Assert.True(report.Runtime.LiveCacheBytes.Limit > 0);
        Assert.NotNull(report.Runtime.CpuPercent);
        Assert.True(report.Database.Bytes.Value > 0);
        Assert.True(report.Database.Connections >= report.Database.ActiveConnections);
        Assert.True(report.Database.ServerConnections.Limit > 0);
        Assert.Equal(0, report.SignalRConnections);
        Assert.True(report.LiveGames.Limit > 0);
        Assert.Equal(10_000_000, report.Storage.Reads.Limit);
        Assert.Equal(before.Emails + 1, report.EmailsToday.Value);
        Assert.Equal("Busy", report.LastCleanup?.Mode);
        Assert.Equal(4, report.LastCleanup?.Processed);
    }

    [Fact]
    public async Task BatchesReplaceTotalsAndCombinePreviousProcessesWithoutDoubleCounting()
    {
        var counters = Factory.Services.GetRequiredService<TechnicalCounters>();
        var store = Factory.Services.GetRequiredService<MonitoringStore>();
        var start = counters.Today();
        var previous = new TechnicalStatistic { Id = Guid.NewGuid(), Day = start.Day, Requests = 3, ServerErrors = 1 };
        var expired = new TechnicalStatistic { Id = Guid.NewGuid(), Day = start.Day.AddDays(-30), Requests = 900 };
        DbContext.AddRange(previous, expired);
        await DbContext.SaveChangesAsync();
        try
        {
            await store.FlushAsync(default);
            Assert.False(await DbContext.TechnicalStatistics.AnyAsync(s => s.Id == expired.Id));
            counters.Request(502, 123);
            await store.FlushAsync(default);
            await store.FlushAsync(default);
            var saved = await DbContext.TechnicalStatistics.AsNoTracking().SingleAsync(s => s.Id == start.Id);
            Assert.Equal(start.Requests + 1, saved.Requests);
            Assert.Equal(start.ServerErrors + 1, saved.ServerErrors);
            counters.Request(204, 10);
            var report = await Read<MonitoringReport>(await Client.GetAsync(Path));
            Assert.Equal(saved.Requests + 4, report.Api.Requests);
            Assert.Equal(saved.ServerErrors + 1, report.Api.ServerErrors);
        }
        finally { await DbContext.TechnicalStatistics.Where(s => s.Id == previous.Id).ExecuteDeleteAsync(); }
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task InterruptedBatchSurvivesMidnightAndRetriesWithTheSameKeys()
    {
        var clock = new TestClock { Now = DateTimeOffset.UtcNow.Date.AddDays(-2) };
        var counters = new TechnicalCounters(clock);
        var store = new MonitoringStore(counters, Factory.Services.GetRequiredService<IServiceScopeFactory>(), clock);
        counters.Request(500, 8);
        counters.Cleanup(null, TimeSpan.FromSeconds(2));
        var yesterday = counters.Today();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.FlushAsync(new CancellationToken(true)));
        clock.Now = clock.Now.AddDays(1);
        counters.EmailSent();
        var today = counters.Today();
        await store.FlushAsync(default);
        var rows = await DbContext.TechnicalStatistics.AsNoTracking().Where(s => s.Id == yesterday.Id || s.Id == today.Id)
            .OrderBy(s => s.Day).ToArrayAsync();
        Assert.Equal(2, rows.Length);
        Assert.Equal(1, rows[0].ServerErrors);
        Assert.Equal("Failed", rows[0].CleanupMode);
        Assert.Equal(0, rows[1].Requests);
        Assert.Equal(1, rows[1].Emails);
    }

    [Fact]
    public void ThresholdsAndConcurrentRequestsAreExact()
    {
        Assert.Null(new ResourceUsage(123, null).Status);
        Assert.Equal("normal", new ResourceUsage(79, 100).Status);
        Assert.Equal("warning", new ResourceUsage(80, 100).Status);
        Assert.Equal("critical", new ResourceUsage(90, 100).Status);
        var counters = new TechnicalCounters(TimeProvider.System);
        Parallel.For(0, 4000, i => counters.Request(i % 2 == 0 ? 404 : 500, 5));
        var snapshot = counters.Today();
        Assert.Equal(4000, snapshot.Requests);
        Assert.Equal(2000, snapshot.ClientErrors);
        Assert.Equal(2000, snapshot.ServerErrors);
        Assert.Equal(20000, snapshot.TotalMilliseconds);
    }

    [Fact]
    public async Task NecessaryCookiesAreScopedAndPlayIsOnlyInitializedOnDemand()
    {
        var options = Factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>();
        foreach (var scheme in new[] { AccountCookies.Scheme, AccountCookies.External })
        {
            var auth = options.Get(scheme);
            Assert.False(auth.SlidingExpiration);
            Assert.Equal(scheme == AccountCookies.Scheme ? TimeSpan.FromDays(7) : TimeSpan.FromMinutes(5), auth.ExpireTimeSpan);
            Assert.True(auth.Cookie.HttpOnly && auth.Cookie.IsEssential);
            Assert.Equal("/", auth.Cookie.Path);
            Assert.Null(auth.Cookie.Domain);
            Assert.Equal(CookieSecurePolicy.Always, auth.Cookie.SecurePolicy);
            Assert.Equal(SameSiteMode.Lax, auth.Cookie.SameSite);
        }
        using var guest = Guest();
        var csrf = await guest.GetAsync("/api/auth/csrf");
        var cookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.StartsWith("__host-quiz-csrf=", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.DoesNotContain("expires=", cookie);
        Assert.DoesNotContain("max-age=", cookie);
        await RefreshCsrfAsync(guest);
        var join = await guest.PostAsJsonAsync("/api/runs/join", new { code = "482731" });
        Assert.Equal(NotFound, join.StatusCode);
        var play = Assert.Single(join.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        foreach (var flag in new[] { "__host-quiz-play=", "secure", "httponly", "path=/", "samesite=lax", "max-age=31536000" })
            Assert.Contains(flag, play);
        Assert.DoesNotContain("domain=", play);
        Assert.True(join.Headers.CacheControl?.NoStore);
        var again = await guest.PostAsJsonAsync("/api/runs/join", new { code = "482731" });
        Assert.False(again.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task ExpiredOrInvalidPlayerIdentityIsIgnoredAndLogoutPreservesOriginalExpiry()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<PlayerIdentity>();
        var protector = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("QuizPlatform.Play.Browser.v1");
        var device = Guid.NewGuid();
        var user = Guid.NewGuid();
        static DefaultHttpContext Browser(string value)
        {
            var http = new DefaultHttpContext();
            http.Request.Headers.Cookie = "__Host-quiz-play=" + value;
            return http;
        }
        var expired = DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds();
        Assert.Equal(Guid.Empty, identity.Get(Browser(protector.Protect($"{device}/{user}/{expired}"))).Device);
        Assert.Equal(Guid.Empty, identity.Get(Browser("invalid")).Device);
        Assert.Equal(device, identity.Get(Browser(protector.Protect($"{device}/"))).Device);
        var until = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var context = Browser(protector.Protect($"{device}/{user}/{until}"));
        identity.Unlink(context);
        var cookie = context.Response.Headers.SetCookie.ToString().Split(';')[0].Split('=')[1];
        Assert.Equal($"{device}//{until}", protector.Unprotect(cookie));
    }
}
