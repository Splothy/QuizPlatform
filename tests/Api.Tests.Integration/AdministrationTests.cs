using System.Net.Http.Json;
using System.Text.Json;
using Api.Dtos.Quizzes;
using Application.Administration;
using Domain.Accounts;
using Domain.Quizzes;
using Infrastructure.Identity;
using Infrastructure.Administration;
using Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Tests.Data.Categories;
using Tests.Data.Quizzes;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class AdministrationTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private const string Password = "Temporary-Tests-94";
    private const string Users = "/api/admin/users";
    private const string Proposals = "/api/category-proposals";

    private async Task<(HttpClient Browser, Guid Id)> AccountAsync(bool admin = false)
    {
        var id = Guid.NewGuid();
        var email = $"{id:N}@example.test";
        var user = Account.Create(id, email, "First", "Last", id.ToString("N"), ProfileType.Student);
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Account>>();
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, admin ? AccountRoles.Admin : AccountRoles.User)).Succeeded);
        string? code = null;
        if (admin)
        {
            await users.ResetAuthenticatorKeyAsync(user);
            await users.SetTwoFactorEnabledAsync(user, true);
            code = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 1))!.Single();
        }

        var http = Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await RefreshCsrfAsync(http);
        (await http.PostAsJsonAsync("/api/auth/login", new { email, password = Password })).EnsureSuccessStatusCode();
        await RefreshCsrfAsync(http);
        if (admin)
        {
            (await http.PostAsJsonAsync("/api/auth/2fa", new { code, recovery = true })).EnsureSuccessStatusCode();
            await RefreshCsrfAsync(http);
        }
        return (http, id);
    }

    private static async Task<Guid> IdAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task UserCanSuggestButCannotApproveOrCreateGlobalCategory()
    {
        var (member, _) = await AccountAsync();
        using var browser = member;
        var input = new { name = "Optics" };
        var proposal = await IdAsync(await member.PostAsJsonAsync(Proposals, input));
        Assert.Equal(Conflict, (await member.PostAsJsonAsync(Proposals, input)).StatusCode);
        Assert.DoesNotContain(input.name, await member.GetStringAsync("/categories"));
        Assert.Equal(Forbidden, (await member.PostAsJsonAsync("/categories", input)).StatusCode);
        var path = $"/api/admin/category-proposals/{proposal}/review";
        var approve = new { decision = "approve" };
        Assert.Equal(Forbidden, (await member.PostAsJsonAsync(path, approve)).StatusCode);
        Assert.Contains(input.name, await Client.GetStringAsync("/api/admin/category-proposals?status=pending"));
        var results = await Task.WhenAll(Client.PostAsJsonAsync(path, approve), Client.PostAsJsonAsync(path, approve));
        Assert.Single(results, r => r.StatusCode == NoContent);
        Assert.Single(results, r => r.StatusCode == Conflict);
        Assert.Contains(input.name, await member.GetStringAsync("/categories"));
        var category = await DbContext.Categories.SingleAsync(c => c.Name == input.name);
        foreach (var decision in new[] { "merge", "reject" })
        {
            var id = await IdAsync(await member.PostAsJsonAsync(Proposals, new { name = "Alias " + decision }));
            var review = new { decision, categoryId = decision == "merge" ? category.Id.Value : (Guid?)null };
            Assert.Equal(NoContent, (await Client.PostAsJsonAsync($"/api/admin/category-proposals/{id}/review", review)).StatusCode);
        }
        Assert.Contains("Merged", await member.GetStringAsync(Proposals));
        Assert.Contains("Rejected", await member.GetStringAsync(Proposals));
    }

    [Fact]
    public async Task MoveCategoryIsAtomicAndDeduplicatesLinks()
    {
        var source = CategoriesTestData.Create("Old");
        var target = CategoriesTestData.Create("New");
        var other = CategoriesTestData.Create("Other");
        DbContext.Categories.AddRange(source, target, other);
        var a = QuizzesTestData.Create("Only", "One", QuizSettings.Empty(), source.Id);
        var b = QuizzesTestData.Create("Both", "Two", QuizSettings.Empty(), source.Id, target.Id, other.Id);
        DbContext.Quizzes.AddRange(a, b);
        await DbContext.SaveChangesAsync();
        var path = $"/categories/{source.Id.Value}";
        var move = path + "?replacementId=" + target.Id.Value;
        Assert.Equal(Conflict, (await Client.DeleteAsync(path)).StatusCode);
        Assert.Equal(BadRequest, (await Client.DeleteAsync(path + "?replacementId=" + source.Id.Value)).StatusCode);
        Assert.Equal(NotFound, (await Client.DeleteAsync(path + "?replacementId=" + Guid.NewGuid())).StatusCode);
        // Fail after the transfer statements, before committing the audit entry.
        await DbContext.Database.ExecuteSqlRawAsync(
            "ALTER TABLE audit_entries ADD CONSTRAINT test_failure CHECK (action <> 'category.delete') NOT VALID");
        try
        {
            Assert.Equal(InternalServerError, (await Client.DeleteAsync(move)).StatusCode);
            Assert.True(await DbContext.Categories.AnyAsync(c => c.Id == source.Id));
            Assert.Equal(2, await DbContext.QuizCategories.CountAsync(l => l.CategoryId == source.Id));
            Assert.Equal(1, await DbContext.QuizCategories.CountAsync(l => l.CategoryId == target.Id));
        }
        finally
        {
            await DbContext.Database.ExecuteSqlRawAsync("ALTER TABLE audit_entries DROP CONSTRAINT test_failure");
        }
        Assert.Equal(NoContent, (await Client.DeleteAsync(move)).StatusCode);
        Assert.False(await DbContext.Categories.AnyAsync(c => c.Id == source.Id));
        Assert.Equal(2, await DbContext.QuizCategories.CountAsync(l => l.CategoryId == target.Id));
        Assert.Equal(1, await DbContext.QuizCategories.CountAsync(l => l.CategoryId == other.Id));
        Assert.Equal(1, await DbContext.AuditEntries.CountAsync(e => e.TargetId == source.Id.Value));
    }

    [Fact]
    public async Task InviteRequiresRecipientConfirmationAndPassword()
    {
        const string email = "invited@example.test";
        var profile = new ProfileInput("Test", "Member", "Invited", "Teacher");
        var response = await Client.PostAsJsonAsync(Users, new { email, profile, role = "SuperAdmin" });
        Assert.Equal(Accepted, response.StatusCode);
        var requestId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestId").GetGuid();
        Assert.False(await DbContext.Users.AnyAsync(u => u.Email == email));
        var code = Factory.Services.GetRequiredService<TestAccountEmail>().Codes[email];
        Assert.Equal(BadRequest, (await Client.PostAsJsonAsync("/api/auth/verify-email", new { requestId, code })).StatusCode);
        Assert.Equal(NoContent, (await Client.PostAsJsonAsync("/api/auth/verify-email",
            new { requestId, code, password = Password })).StatusCode);
        var accounts = await Client.GetFromJsonAsync<Page<UserRow>>(Users + "?search=invited&pageSize=1");
        Assert.Equal("User", Assert.Single(accounts!.Items).Role);
    }

    [Fact]
    public async Task AdminCanManageOnlyMembersAndCannotChangeGlobalSettings()
    {
        var (admin, adminId) = await AccountAsync(true);
        var (member, id) = await AccountAsync();
        using var a = admin;
        using var m = member;
        var path = $"{Users}/{id}";
        var settings = await Client.GetFromJsonAsync<SettingsInput>("/api/admin/settings");
        Assert.Equal(Forbidden, (await admin.PutAsJsonAsync("/api/admin/settings", settings)).StatusCode);
        Assert.Equal(Forbidden, (await admin.GetAsync("/api/admin/monitoring")).StatusCode);
        Assert.Equal(Forbidden, (await admin.DeleteAsync($"{Users}/{adminId}")).StatusCode);
        Assert.Equal(Forbidden, (await admin.DeleteAsync($"{Users}/{AccountsConfiguration.OwnerId}")).StatusCode);
        Assert.Equal(Forbidden, (await Client.DeleteAsync($"{Users}/{AccountsConfiguration.OwnerId}")).StatusCode);
        Assert.Equal(Forbidden, (await member.GetAsync("/api/admin/audit")).StatusCode);
        foreach (var excessive in new[] { new Limits(21), new Limits(QuestionLimit: 101),
                     new Limits(StorageMb: 51), new Limits(PlayerLimit: 101) })
            Assert.Equal(Forbidden, (await admin.PutAsJsonAsync(path + "/limits", excessive)).StatusCode);
        Assert.Equal(NoContent, (await admin.PutAsJsonAsync(path + "/limits", new Limits(20, 100, 50, 100))).StatusCode);
        Assert.Equal(NoContent, (await admin.DeleteAsync(path + "/limits")).StatusCode);
        try
        {
            var increased = settings! with { AdminMaximum = new Limits(21, 101, 51, 101) };
            (await Client.PutAsJsonAsync("/api/admin/settings", increased)).EnsureSuccessStatusCode();
            Assert.Equal(NoContent, (await admin.PutAsJsonAsync(path + "/limits", increased.AdminMaximum)).StatusCode);
        }
        finally
        {
            (await Client.PutAsJsonAsync("/api/admin/settings", settings)).EnsureSuccessStatusCode();
        }
        Assert.Equal(NoContent, (await admin.PutAsJsonAsync(path, new ProfileInput("One", "Two", "Altered", "Teacher"))).StatusCode);
        Assert.Contains("Altered", await admin.GetStringAsync(path));
        Assert.Equal(BadRequest, (await admin.PostAsJsonAsync(path + "/block",
            new BlockInput("reason", true, Until: DateTimeOffset.UtcNow.AddDays(-1)))).StatusCode);
        foreach (var days in new[] { 1, 3, 7, 14, 30 })
        {
            Assert.Equal(NoContent, (await admin.PostAsJsonAsync(path + "/block", new BlockInput("reason", true, days))).StatusCode);
            Assert.Equal(Unauthorized, (await member.GetAsync("/api/auth/me")).StatusCode);
            Assert.True((await admin.GetFromJsonAsync<UserRow>(path))!.BlockQuizzes);
            Assert.Equal(NoContent, (await admin.PostAsync(path + "/unblock", null)).StatusCode);
        }
        Assert.Equal(NoContent, (await admin.PostAsJsonAsync(path + "/block",
            new BlockInput("indefinite", false, Permanent: true))).StatusCode);
        Assert.Contains("indefinite", await Client.GetStringAsync("/api/admin/audit?targetId=" + id));
        Assert.Equal(NoContent, (await admin.PostAsync(path + "/unblock", null)).StatusCode);
        Assert.Equal(NoContent, (await admin.DeleteAsync(path)).StatusCode);
        Assert.Equal(NoContent, (await admin.PostAsync(path + "/restore", null)).StatusCode);
        Assert.Equal(OK, (await Client.GetAsync("/api/admin/overview")).StatusCode);
        Assert.Equal(OK, (await Client.GetAsync("/api/admin/categories?used=false")).StatusCode);
    }

    [Fact]
    public async Task ParallelCreatesCannotBypassPersonalQuotaOrFreeItByTrashing()
    {
        var (member, id) = await AccountAsync();
        using var browser = member;
        var category = await DbContext.Categories.FirstAsync();
        var path = $"{Users}/{id}/limits";
        Assert.Equal(NoContent, (await Client.PutAsJsonAsync(path, new Limits(1))).StatusCode);
        Task<HttpResponseMessage> Create(string title) => member.PostAsJsonAsync("/quizzes",
            new { title, description = "Description", categoryIds = new[] { category.Id.Value },
                settings = new QuizSettingsDto(30, true, true) });
        var parallel = await Task.WhenAll(Create("Quiz One"), Create("Quiz Two"));
        var created = Assert.Single(parallel, r => r.StatusCode == Created);
        Assert.Single(parallel, r => r.StatusCode == Conflict);
        var quizId = await IdAsync(created);
        Assert.Equal(NoContent, (await member.DeleteAsync("/quizzes/" + quizId)).StatusCode);
        Assert.Equal(Conflict, (await Create("Quiz Three")).StatusCode);
        Assert.Contains(quizId.ToString(), await Client.GetStringAsync($"/api/admin/quizzes?status=trash&ownerId={id}"));
    }

    [Fact]
    public async Task ReportsArePrivateAndBlockedQuizIsFrozenOnlyDuringReview()
    {
        var (member, ownerId) = await AccountAsync();
        var (reporter, _) = await AccountAsync();
        using var a = member;
        using var b = reporter;
        var category = await DbContext.Categories.FirstAsync();
        var quiz = Quiz.New(QuizId.New(), "Report test", "Description", QuizSettings.Empty(), ownerId);
        quiz.AddCategory(category.Id);
        DbContext.Quizzes.Add(quiz);
        await DbContext.SaveChangesAsync();
        var id = quiz.Id.Value;
        var input = new ReportInput("spam", "private comment", id);
        Assert.Equal(NotFound, (await reporter.PostAsJsonAsync("/api/reports", input)).StatusCode);
        await DbContext.Quizzes.Where(q => q.Id == quiz.Id).ExecuteUpdateAsync(s => s.SetProperty(q => q.IsDraft, false));
        var submitted = await Task.WhenAll(reporter.PostAsJsonAsync("/api/reports", input),
            reporter.PostAsJsonAsync("/api/reports", input));
        var reportId = await IdAsync(Assert.Single(submitted, r => r.StatusCode == Created));
        Assert.Single(submitted, r => r.StatusCode == Conflict);
        var reports = await Client.GetStringAsync("/api/admin/reports");
        using var document = JsonDocument.Parse(reports);
        var submittedReport = document.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == reportId);
        Assert.Equal("Report test", submittedReport.GetProperty("title").GetString());
        Assert.True(submittedReport.GetProperty("canBlockUser").GetBoolean());
        Assert.True(submittedReport.GetProperty("canModerateQuiz").GetBoolean());
        Assert.True(submittedReport.GetProperty("canBlockQuiz").GetBoolean());
        var decision = "/api/admin/reports/" + reportId + "/decision";
        var block = new { action = "block", reason = "Quiz error" };
        Assert.Equal(Forbidden, (await member.PostAsJsonAsync(decision, block)).StatusCode);
        Assert.Equal(NoContent, (await Client.PostAsJsonAsync(decision, block)).StatusCode);
        Assert.Equal(Conflict, (await Client.PostAsJsonAsync(decision, block)).StatusCode);

        const string notices = "/api/notifications";
        var list = await member.GetStringAsync(notices);
        Assert.DoesNotContain("private comment", list);
        Assert.Contains("Quiz error", list);
        using var messages = JsonDocument.Parse(list);
        var notice = messages.RootElement.GetProperty("items")[0];
        var messageId = notice.GetProperty("id").GetGuid();
        Assert.Equal("library", notice.GetProperty("target").GetProperty("destination").GetString());
        Assert.Equal(id, notice.GetProperty("target").GetProperty("quizId").GetGuid());
        using var other = JsonDocument.Parse(await reporter.GetStringAsync(notices));
        Assert.Equal(JsonValueKind.Null, other.RootElement.GetProperty("items")[0].GetProperty("target").ValueKind);
        using var mine = JsonDocument.Parse(await member.GetStringAsync($"/api/quizzes/mine?quizId={id}"));
        Assert.Equal(1, mine.RootElement.GetProperty("total").GetInt32());
        using var foreign = JsonDocument.Parse(await reporter.GetStringAsync($"/api/quizzes/mine?quizId={id}"));
        Assert.Equal(0, foreign.RootElement.GetProperty("total").GetInt32());
        var read = $"{notices}/{messageId}/read";
        Assert.Equal(NotFound, (await reporter.PostAsync(read, null)).StatusCode);
        Assert.Equal(NoContent, (await member.PostAsync(read, null)).StatusCode);
        var first = await DbContext.Notices.AsNoTracking().SingleAsync(n => n.Id == messageId);
        Assert.Equal(first.ReadAt!.Value.AddDays(7), first.ExpiresAt);
        Assert.Equal(NoContent, (await member.PostAsync(read, null)).StatusCode);
        Assert.Equal(first.ReadAt, (await DbContext.Notices.AsNoTracking().SingleAsync(n => n.Id == messageId)).ReadAt);
        Assert.DoesNotContain("Quiz error", await reporter.GetStringAsync(notices));
        var request = $"/api/quizzes/{id}/review";
        var moderate = $"/api/admin/quizzes/{id}/moderate";
        var update = new UpdateQuizDto(id, "Revised", "Description", [category.Id.Value], new QuizSettingsDto(30, true, true));
        Assert.Equal(NotFound, (await reporter.PostAsync(request, null)).StatusCode);
        Assert.Equal(NoContent, (await member.PostAsync(request, null)).StatusCode);
        Assert.Equal(NotFound, (await member.PutAsJsonAsync("/quizzes", update)).StatusCode);
        Assert.Equal(NoContent, (await member.DeleteAsync(request)).StatusCode);
        (await member.PutAsJsonAsync("/quizzes", update)).EnsureSuccessStatusCode();
        foreach (var action in new[] { "reject", "approve" })
        {
            Assert.Equal(NoContent, (await member.PostAsync(request, null)).StatusCode);
            var resolution = new { action, reason = "Review" };
            Assert.Equal(Forbidden, (await member.PostAsJsonAsync(moderate, resolution)).StatusCode);
            Assert.Equal(NoContent, (await Client.PostAsJsonAsync(moderate, resolution)).StatusCode);
        }
        Assert.False(await DbContext.Quizzes.AnyAsync(q => q.Id == quiz.Id && q.IsBlocked));
    }

    [Fact]
    public async Task AccountTrashRestoresOnlyAssociatedQuizzesAndCleanupHonorsDeadlines()
    {
        var (member, id) = await AccountAsync();
        using var browser = member;
        var earlier = Quiz.New(QuizId.New(), "Earlier", "Description", QuizSettings.Empty(), id);
        var current = Quiz.New(QuizId.New(), "Current", "Description", QuizSettings.Empty(), id);
        earlier.MoveToTrash(DateTime.UtcNow);
        DbContext.Quizzes.AddRange(earlier, current);
        await DbContext.SaveChangesAsync();
        var path = $"{Users}/{id}";
        Assert.Equal(NoContent, (await Client.DeleteAsync(path)).StatusCode);
        Assert.Equal(NoContent, (await Client.PostAsync(path + "/restore", null)).StatusCode);
        Assert.True(await DbContext.Quizzes.AnyAsync(q => q.Id == current.Id && q.DeletedAt == null));
        Assert.True(await DbContext.Quizzes.AnyAsync(q => q.Id == earlier.Id && q.DeletedAt != null));
        Assert.Equal(NoContent, (await Client.DeleteAsync(path)).StatusCode);
        await DbContext.Quizzes.Where(q => q.OwnerId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.DeletedAt, DateTime.UtcNow.AddDays(-2)));
        await DbContext.Users.Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAt, DateTime.UtcNow.AddDays(-31)));
        Assert.Equal(Conflict, (await Client.PostAsync(path + "/restore", null)).StatusCode);
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TrashCleanup>().RunAsync(default);
        Assert.False(await DbContext.Quizzes.AnyAsync(q => q.OwnerId == id));
        Assert.False(await DbContext.Users.AnyAsync(u => u.Id == id));
    }

    [Fact]
    public async Task GlobalLimitsAndMaintenanceAreAppliedWithoutRestart()
    {
        var (member, id) = await AccountAsync();
        using var browser = member;
        const string path = "/api/admin/settings";
        var initial = (await Client.GetFromJsonAsync<SettingsInput>(path))!;
        Assert.Equal(new Limits(5, 50, 10, 50), initial.Defaults);
        Assert.Equal(new Limits(20, 100, 50, 100), initial.AdminMaximum);
        var updated = initial with
        {
            RegistrationEnabled = false,
            Defaults = initial.Defaults with { QuizLimit = 1, QuestionLimit = 1, StorageMb = 1 }
        };
        var category = await DbContext.Categories.FirstAsync();
        var question = new
        {
            text = "Choose", answers = Enumerable.Range(0,4).Select(i => new { text = "Answer " + i, isCorrect = i == 0 })
        };
        Task<HttpResponseMessage> Create(string title, int count) => member.PostAsJsonAsync("/quizzes", new
        {
            title, description = "Text", categoryIds = new[] { category.Id.Value },
            settings = new QuizSettingsDto(20, false, false), questions = Enumerable.Repeat(question, count)
        });
        try
        {
            Assert.Equal(NoContent, (await Client.PutAsJsonAsync(path, updated)).StatusCode);
            Assert.Equal(Forbidden, (await member.PostAsJsonAsync("/api/auth/register", new { })).StatusCode);
            Assert.Equal(Conflict, (await Create("Large", 2)).StatusCode);
            var quizId = await IdAsync(await Create("Small", 1));
            Assert.Equal(Conflict, (await Create("Another", 1)).StatusCode);
            Assert.Equal(NoContent, (await Client.PutAsJsonAsync($"{Users}/{id}/limits", new Limits(2, 2))).StatusCode);
            Assert.Equal(Created, (await Create("Large", 2)).StatusCode);
            Assert.Equal(NoContent, (await Client.DeleteAsync($"{Users}/{id}/limits")).StatusCode);
            Assert.Equal(2, (await member.GetFromJsonAsync<QuizListItemDto[]>("/quizzes"))!.Length);
            using var image = new MultipartFormDataContent();
            image.Add(new ByteArrayContent(new byte[1024 * 1024 + 1]), "file", "large.png");
            Assert.Equal(Conflict, (await member.PostAsync($"/quizzes/{quizId}/images", image)).StatusCode);
            Assert.Equal(NoContent, (await Client.PutAsJsonAsync(path, updated with { Maintenance = true })).StatusCode);
            Assert.Equal(ServiceUnavailable, (await Client.GetAsync("/health/ready")).StatusCode);
            Assert.Equal(ServiceUnavailable, (await member.GetAsync("/health/ready")).StatusCode);
            Assert.Equal(ServiceUnavailable, (await member.GetAsync("/quizzes")).StatusCode);
            Assert.Equal(OK, (await Client.GetAsync(path)).StatusCode);
        }
        finally
        {
            (await Client.PutAsJsonAsync(path, initial)).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task AvatarItemsAreManagedByAdminsAndOnlyEnabledOnesAreVisible()
    {
        var (member, _) = await AccountAsync();
        using var browser = member;
        const string path = "/api/admin/avatars";
        var item = new AvatarInput("clothing", "Hat", "hat", true);
        Assert.Equal(Forbidden, (await member.PostAsJsonAsync(path, item)).StatusCode);
        var id = await IdAsync(await Client.PostAsJsonAsync(path, item));
        Assert.Contains("hat", await member.GetStringAsync("/api/avatars"));
        Assert.Equal(NoContent, (await Client.PutAsJsonAsync($"{path}/{id}", item with { Enabled = false })).StatusCode);
        Assert.DoesNotContain("hat", await member.GetStringAsync("/api/avatars"));
        Assert.Contains("hat", await Client.GetStringAsync(path + "?kind=clothing"));
        Assert.Equal(NoContent, (await Client.DeleteAsync($"{path}/{id}")).StatusCode);
    }

    [Fact]
    public async Task LoginPolicyCountsFailedLogins()
    {
        var (member, id) = await AccountAsync();
        using var browser = member;
        const string path = "/api/admin/settings";
        var initial = (await Client.GetFromJsonAsync<SettingsInput>(path))!;
        var email = $"{id:N}@example.test";
        try
        {
            (await Client.PutAsJsonAsync(path, initial with { LoginAttempts = 2 })).EnsureSuccessStatusCode();
            for (var i = 0; i < 2; i++)
                Assert.Equal(Unauthorized, (await member.PostAsJsonAsync("/api/auth/login",
                    new { email, password = "incorrect" })).StatusCode);
            Assert.True(await DbContext.Users.AnyAsync(u => u.Id == id && u.LockoutEnd > DateTimeOffset.UtcNow));
            Assert.Equal(Unauthorized, (await member.PostAsJsonAsync("/api/auth/login",
                new { email, password = Password })).StatusCode);
        }
        finally
        {
            (await Client.PutAsJsonAsync(path, initial)).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task ModeratorCannotSeeOrResolveAReportOnTheirOwnQuiz()
    {
        var (admin, ownerId) = await AccountAsync(true);
        var (member, _) = await AccountAsync();
        using var a = admin;
        using var b = member;
        var quiz = Quiz.New(QuizId.New(), "My quiz", "Quiz", QuizSettings.Empty(), ownerId);
        DbContext.Quizzes.Add(quiz);
        await DbContext.SaveChangesAsync();
        await DbContext.Quizzes.Where(q => q.Id == quiz.Id).ExecuteUpdateAsync(set => set.SetProperty(q => q.IsDraft, false));
        var report = new ReportInput("other", "private evidence", quiz.Id.Value);
        var id = await IdAsync(await member.PostAsJsonAsync("/api/reports", report));
        Assert.DoesNotContain("private evidence", await admin.GetStringAsync("/api/admin/reports"));
        var decision = new { action = "dismiss", reason = "Reviewed" };
        var path = $"/api/admin/reports/{id}/decision";
        Assert.Equal(Forbidden, (await admin.PostAsJsonAsync(path, decision)).StatusCode);
        Assert.Equal(NoContent, (await Client.PostAsJsonAsync(path, decision)).StatusCode);
        Assert.Equal(Created, (await member.PostAsJsonAsync("/api/reports", report)).StatusCode);
    }
}
