using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Api.Dtos.Quizzes;
using Infrastructure.Identity;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Tests.Data.Categories;
using Xunit;
using static System.Net.HttpStatusCode;
using static Tests.Common.BaseIntegrationTest;

namespace Api.Tests.Integration;

public sealed class AccountTests(IntegrationTestWebFactory factory) : IClassFixture<IntegrationTestWebFactory>
{
    private const string Password = "Testing-Only-942";
    private TestAccountEmail Mail => factory.Services.GetRequiredService<TestAccountEmail>();

    private async Task<HttpClient> Browser()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        await RefreshCsrfAsync(client);
        return client;
    }

    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> Register(HttpClient client, string email, string nickname)
        => client.PostAsJsonAsync("/api/auth/register", new
        {
            email, password = Password, nickname, firstName = "Іван", lastName = "Коваль",
            profileType = "Student", role = "SuperAdmin"
        });

    private async Task<Guid> Begin(HttpClient client, string email, string nickname)
    {
        var response = await Register(client, email, nickname);
        Assert.Equal(Accepted, response.StatusCode);
        Assert.Matches("^[0-9]{6}$", Mail.Codes[email]);
        return (await Body(response)).GetProperty("requestId").GetGuid();
    }

    private static async Task Login(HttpClient client, string email, string expected = "authenticated",
        string password = Password)
    {
        var result = await Body(await client.PostAsJsonAsync("/api/auth/login", new { email, password }));
        Assert.Equal(expected, result.GetProperty("next").GetString());
        await RefreshCsrfAsync(client);
    }

    private async Task<Guid> Signup(HttpClient client, string name)
    {
        var email = name + "@example.test";
        var requestId = await Begin(client, email, name);
        var verification = new { requestId, code = Mail.Codes[email] };
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/verify-email", verification)).StatusCode);
        Assert.Equal(BadRequest, (await client.PostAsJsonAsync("/api/auth/verify-email", verification)).StatusCode);
        await Login(client, email);
        using var me = await client.GetAsync("/api/auth/me");
        Assert.True(me.Headers.CacheControl?.NoStore);
        Assert.True(me.Headers.CacheControl?.Private);
        var profile = await Body(me);
        Assert.Equal("User", profile.GetProperty("role").GetString());
        return profile.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task ProfileChangesOnlyPersonalFieldsAndSuggestsAvailableNicknames()
    {
        using var client = await Browser();
        using var other = await Browser();
        var input = new { firstName = " Денис ", lastName = "Коваль", nickname = "Мій нік!",
            profileType = "Teacher", avatar = 2, role = "Admin", email = "ignored@example.test" };
        Assert.Equal(Unauthorized, (await client.PutAsJsonAsync("/api/auth/me", input)).StatusCode);
        await Signup(other, "denys");
        var suggestion = await Body(await client.PostAsJsonAsync("/api/auth/nickname-suggestion",
            new { firstName = "Денис" }));
        Assert.Equal("Denys1", suggestion.GetProperty("nickname").GetString());
        var id = await Signup(client, "editing");
        Assert.Equal(Conflict, (await client.PutAsJsonAsync("/api/auth/me", input with { nickname = " Denys " })).StatusCode);
        Assert.Equal(BadRequest, (await client.PutAsJsonAsync("/api/auth/me", input with { profileType = "Admin" })).StatusCode);
        Assert.Equal(BadRequest, (await client.PutAsJsonAsync("/api/auth/me", input with { avatar = 4 })).StatusCode);
        Assert.Equal(NoContent, (await client.PutAsJsonAsync("/api/auth/me", input)).StatusCode);
        var me = await Body(await client.GetAsync("/api/auth/me"));
        Assert.Equal(id, me.GetProperty("id").GetGuid());
        Assert.Equal("Денис", me.GetProperty("firstName").GetString());
        Assert.Equal(input.nickname, me.GetProperty("nickname").GetString());
        Assert.Equal(2, me.GetProperty("avatar").GetInt32());
        Assert.Equal("Teacher", me.GetProperty("profileType").GetString());
        Assert.Equal("User", me.GetProperty("role").GetString());
        Assert.Equal("editing@example.test", me.GetProperty("email").GetString());
        Assert.True(me.GetProperty("hasPassword").GetBoolean());
        Assert.False(me.GetProperty("googleLinked").GetBoolean());
    }

    [Fact]
    public async Task EmailChangeRequiresBothCodesInTheSameSessionAndSignsOutAllDevices()
    {
        using var client = await Browser();
        using var second = await Browser();
        var id = await Signup(client, "previous");
        const string oldEmail = "previous@example.test", newEmail = "replacement@example.test";
        await Login(second, oldEmail);
        const string path = "/api/auth/me/email";
        var input = new { newEmail, proof = new { password = Password } };
        Assert.Equal(Unauthorized, (await client.PostAsJsonAsync(path,
            input with { proof = new { password = "Wrong" } })).StatusCode);
        Assert.Equal(ServiceUnavailable, (await client.PostAsJsonAsync(path,
            input with { newEmail = "quota@example.test" })).StatusCode);
        var request = await Body(await client.PostAsJsonAsync(path, input));
        Assert.Equal(TooManyRequests, (await client.PostAsJsonAsync(path, input)).StatusCode);
        var pair = new { requestId = request.GetProperty("requestId").GetGuid(),
            oldCode = Mail.Codes[oldEmail], newCode = Mail.Codes[newEmail] };
        Assert.NotEqual(pair.oldCode, pair.newCode);
        Assert.Equal(BadRequest, (await second.PostAsJsonAsync(path + "/confirm", pair)).StatusCode);
        Assert.Equal(BadRequest, (await client.PostAsJsonAsync(path + "/confirm", pair with { newCode = pair.oldCode })).StatusCode);
        Assert.Equal(BadRequest, (await client.PostAsJsonAsync(path + "/confirm", pair with { oldCode = pair.newCode })).StatusCode);
        Assert.Equal(NoContent, (await client.PostAsJsonAsync(path + "/confirm", pair)).StatusCode);
        Assert.Contains(oldEmail, Mail.EmailChanges);
        Assert.Equal(Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(Unauthorized, (await second.GetAsync("/api/auth/me")).StatusCode);
        await RefreshCsrfAsync(client);
        Assert.Equal(Unauthorized, (await client.PostAsJsonAsync("/api/auth/login",
            new { email = oldEmail, password = Password })).StatusCode);
        await Login(client, newEmail);
        Assert.Equal(id, (await Body(await client.GetAsync("/api/auth/me"))).GetProperty("id").GetGuid());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExpiredOrExhaustedEmailChangeDoesNotChangeProfileOrSession(bool expired)
    {
        using var client = await Browser();
        var name = expired ? "change-expired" : "change-exhausted";
        await Signup(client, name);
        var email = name + "@example.test";
        var newEmail = name + "-new@example.test";
        const string path = "/api/auth/me/email/confirm";
        var result = await Body(await client.PostAsJsonAsync("/api/auth/me/email",
            new { newEmail, proof = new { password = Password } }));
        var requestId = result.GetProperty("requestId").GetGuid();
        var pair = new { requestId, oldCode = Mail.Codes[email], newCode = Mail.Codes[newEmail] };
        if (expired)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.EmailChallenges.Where(c => c.Id == requestId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow));
        }
        else
        {
            var wrong = pair with { newCode = pair.oldCode };
            for (var i = 0; i < 5; i++)
                Assert.Equal(BadRequest, (await client.PostAsJsonAsync(path, wrong)).StatusCode);
        }
        Assert.Equal(BadRequest, (await client.PostAsJsonAsync(path, pair)).StatusCode);
        Assert.Equal(email, (await Body(await client.GetAsync("/api/auth/me"))).GetProperty("email").GetString());
        Assert.DoesNotContain(email, Mail.EmailChanges);
    }

    [Fact]
    public async Task ChangingEmailChecksAvailabilityAgainAtConfirmation()
    {
        using var client = await Browser();
        using var second = await Browser();
        await Signup(client, "change");
        const string newEmail = "race@example.test";
        var request = await Body(await client.PostAsJsonAsync("/api/auth/me/email",
            new { newEmail, proof = new { password = Password } }));
        var confirmation = new { requestId = request.GetProperty("requestId").GetGuid(),
            oldCode = Mail.Codes["change@example.test"], newCode = Mail.Codes[newEmail] };
        await Signup(second, "race");
        Assert.Equal(Conflict, (await client.PostAsJsonAsync("/api/auth/me/email/confirm", confirmation)).StatusCode);
        Assert.Equal("change@example.test", (await Body(await client.GetAsync("/api/auth/me"))).GetProperty("email").GetString());
    }

    [Fact]
    public async Task DeletionAndRestorationRequireTheSecondFactorAndRespectTheThirtyDayDeadline()
    {
        using var client = await Browser();
        var id = await Signup(client, "recover");
        var key = (await Body(await client.PostAsync("/api/auth/2fa/setup", null))).GetProperty("key").GetString()!;
        var codes = (await Body(await client.PostAsJsonAsync("/api/auth/2fa/enable", new { code = Totp(key) })))
            .GetProperty("recoveryCodes");
        await RefreshCsrfAsync(client);
        var password = new { password = Password };
        Assert.Equal(Unauthorized, (await client.PostAsJsonAsync("/api/auth/me/email",
            new { newEmail = "changed@example.test", proof = password })).StatusCode);
        Assert.Equal(Unauthorized, (await client.PostAsJsonAsync("/api/auth/me/delete", new { confirm = true, proof = password })).StatusCode);
        var proof = new { password = Password, code = codes[0].GetString(), recovery = true };
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/me/delete", new { confirm = true, proof })).StatusCode);
        await RefreshCsrfAsync(client);
        const string email = "recover@example.test";
        Assert.Equal(Conflict, (await Register(client, email, "new-account")).StatusCode);
        var suggestion = await Body(await client.PostAsJsonAsync("/api/auth/nickname-suggestion",
            new { firstName = "Recover" }));
        Assert.Equal("Recover1", suggestion.GetProperty("nickname").GetString());
        Assert.Equal(Unauthorized, (await client.PostAsJsonAsync("/api/auth/restore", new { email, proof })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAt, DateTime.UtcNow.AddDays(-30)));
        var restore = new { email, proof = proof with { code = codes[1].GetString() } };
        Assert.Equal(Unauthorized, (await client.PostAsJsonAsync("/api/auth/restore", restore)).StatusCode);
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAt, DateTime.UtcNow.AddDays(-29)));
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/restore", restore)).StatusCode);
        Assert.Equal(Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        await Login(client, email, "2fa");
    }

    [Fact]
    public async Task PrivateQuizAndCategoryLinksAreScopedToTheAuthenticatedOwner()
    {
        using var first = await Browser();
        using var second = await Browser();
        Assert.Equal(Unauthorized, (await first.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(Unauthorized, (await first.GetAsync($"/api/admin/users/{Guid.NewGuid()}/role")).StatusCode);
        var owner = await Signup(first, "first");
        var other = await Signup(second, "second");
        Assert.Equal(Forbidden, (await second.PostAsJsonAsync("/categories", new { name = "Fake" })).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var category = CategoriesTestData.Create("Language");
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        var request = new
        {
            title = "Private title", description = "My questions", ownerId = other,
            categoryIds = new[] { category.Id.Value }, settings = new QuizSettingsDto(30, false, true)
        };
        var quiz = await Body(await first.PostAsJsonAsync("/quizzes", request));
        var id = quiz.GetProperty("id").GetGuid();
        var path = "/quizzes/" + id;
        Assert.Equal(owner, (await db.Quizzes.SingleAsync()).OwnerId);
        Assert.Equal(OK, (await first.GetAsync(path)).StatusCode);
        Assert.Equal(NotFound, (await second.GetAsync(path)).StatusCode);
        Assert.Equal(NotFound, (await second.GetAsync(path + "/images")).StatusCode);
        Assert.Equal(NotFound, (await second.PutAsJsonAsync("/quizzes", new UpdateQuizDto(
            id, "Change", request.description, request.categoryIds, request.settings))).StatusCode);
        Assert.Equal(NotFound, (await second.DeleteAsync(path)).StatusCode);
        Assert.Empty(await second.GetFromJsonAsync<QuizListItemDto[]>("/quizzes") ?? throw new InvalidOperationException());
        Assert.DoesNotContain(request.title, await second.GetStringAsync("/categories"));
        Assert.Equal(Created, (await second.PostAsJsonAsync("/quizzes", request)).StatusCode);
        first.DefaultRequestHeaders.Remove("X-CSRF-Token");
        Assert.Equal(BadRequest, (await first.DeleteAsync(path)).StatusCode);
        Assert.Equal(OK, (await first.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task SimultaneousConfirmationsReserveOneNicknameAndCanContinueWithoutAnotherCode()
    {
        using var client = await Browser();
        var emails = new[] { "a@example.test", "b@example.test" };
        var ids = new[] { await Begin(client, emails[0], "Студент"), await Begin(client, emails[1], "студент") };
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Users.AnyAsync(u => emails.Contains(u.Email!)));
        var results = await Task.WhenAll(ids.Select((requestId, i) =>
            client.PostAsJsonAsync("/api/auth/verify-email", new { requestId, code = Mail.Codes[emails[i]] })));
        Assert.Single(results, r => r.StatusCode == NoContent);
        var conflict = Assert.Single(results, r => r.StatusCode == Conflict);
        var json = await conflict.Content.ReadFromJsonAsync<JsonElement>();
        var proof = new
        {
            requestId = json.GetProperty("requestId").GetGuid(),
            continuation = json.GetProperty("continuation").GetString(), nickname = "Новий нік 1"
        };
        var retries = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            client.PostAsJsonAsync("/api/auth/verify-email", proof)));
        Assert.Single(retries, r => r.StatusCode == NoContent);
        Assert.Single(retries, r => r.StatusCode == BadRequest);
        Assert.Equal(Conflict, (await Register(client, emails[0], "Someone")).StatusCode);
        Assert.Equal(2, await db.Users.CountAsync(u => emails.Contains(u.Email!)));
    }

    [Fact]
    public async Task OnlyOneConcurrentResendWinsAndThePreviousRequestIsInvalidated()
    {
        using var client = await Browser();
        const string email = "resend@example.test";
        var first = await Begin(client, email, "Resend");
        var oldCode = Mail.Codes[email];
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.EmailChallenges.Where(c => c.Id == first)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CreatedAt, DateTime.UtcNow.AddSeconds(-61)));
        var attempts = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Register(client, email, "Resend")));
        var accepted = Assert.Single(attempts, response => response.StatusCode == Accepted);
        Assert.Equal(5, attempts.Count(response => response.StatusCode == TooManyRequests));
        var requestId = (await Body(accepted)).GetProperty("requestId").GetGuid();
        Assert.NotEqual(first, requestId);
        Assert.Equal(requestId, await db.EmailChallenges.Where(c => c.Email == email).Select(c => c.Id).SingleAsync());
        Assert.Equal(BadRequest, (await client.PostAsJsonAsync("/api/auth/verify-email",
            new { requestId = first, code = oldCode })).StatusCode);
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/verify-email",
            new { requestId, code = Mail.Codes[email] })).StatusCode);
    }

    [Fact]
    public async Task PasswordResetCooldownPreservesTheFirstCodeAndDoesNotExposeRegistration()
    {
        using var client = await Browser();
        const string email = "recovery-limit@example.test";
        await Signup(client, "recovery-limit");
        const string path = "/api/auth/forgot-password";
        var first = await Body(await client.PostAsJsonAsync(path, new { email }));
        var code = Mail.Codes[email];
        foreach (var address in new[] { email, "unused@example.test" })
        {
            using var response = await client.PostAsJsonAsync(path, new { email = address });
            Assert.Equal(Accepted, response.StatusCode);
            var dummy = (await Body(response)).GetProperty("requestId").GetGuid();
            Assert.NotEqual(first.GetProperty("requestId").GetGuid(), dummy);
        }
        Assert.False(Mail.Codes.ContainsKey("unused@example.test"));
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/reset-password",
            new { requestId = first.GetProperty("requestId"), code, password = "Replacement-42" })).StatusCode);
    }

    [Fact]
    public async Task UnsentExpiredAndExhaustedCodesCannotCreateAnAccount()
    {
        using var client = await Browser();
        Assert.Equal(ServiceUnavailable, (await Register(client, "quota@example.test", "quota")).StatusCode);
        await using var check = factory.Services.CreateAsyncScope();
        Assert.False(await check.ServiceProvider.GetRequiredService<ApplicationDbContext>().EmailChallenges
            .AnyAsync(c => c.Email == "quota@example.test"));
        const string email = "limit@example.test";
        var requestId = await Begin(client, email, "Limit");
        Assert.Equal(TooManyRequests, (await Register(client, email, "Limit")).StatusCode);
        var wrong = Mail.Codes[email] == "000000" ? "111111" : "000000";
        for (var i = 0; i < 5; i++)
            Assert.Equal(BadRequest, (await client.PostAsJsonAsync("/api/auth/verify-email",
                new { requestId, code = wrong })).StatusCode);
        Assert.Equal(BadRequest, (await client.PostAsJsonAsync("/api/auth/verify-email",
            new { requestId, code = Mail.Codes[email] })).StatusCode);

        const string expired = "expired@example.test";
        requestId = await Begin(client, expired, "Expired");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.EmailChallenges.Where(c => c.Id == requestId)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        Assert.Equal(BadRequest, (await client.PostAsJsonAsync("/api/auth/verify-email",
            new { requestId, code = Mail.Codes[expired] })).StatusCode);
    }

    [Fact]
    public async Task PasswordResetAndLogoutAllInvalidateEverySession()
    {
        using var a = await Browser();
        using var b = await Browser();
        await Signup(a, "reset");
        const string email = "reset@example.test";
        await Login(b, email);
        var result = await Body(await b.PostAsJsonAsync("/api/auth/forgot-password", new { email }));
        var reset = new { requestId = result.GetProperty("requestId").GetGuid(),
            code = Mail.Codes[email], password = "Replacement-42" };
        Assert.Equal(NoContent, (await b.PostAsJsonAsync("/api/auth/reset-password", reset)).StatusCode);
        Assert.Contains(email, Mail.PasswordChanges);
        foreach (var client in new[] { a, b })
        {
            Assert.Equal(Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
            await RefreshCsrfAsync(client);
            await Login(client, email, password: reset.password);
        }
        Assert.Equal(NoContent, (await a.PostAsync("/api/auth/logout-all", null)).StatusCode);
        Assert.Equal(Unauthorized, (await b.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task OwnerRequiresAnAuthenticatorAndRecoveryCodesAreSingleUse()
    {
        using var client = await Browser();
        const string email = "master@example.test";
        await using var scope = factory.Services.CreateAsyncScope();
        var setup = scope.ServiceProvider.GetRequiredService<OwnerSetup>();
        await setup.InitializeAsync(email, Password, "master", CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            setup.InitializeAsync(email, Password, "master", CancellationToken.None));
        await Login(client, email, "setup");
        Assert.Equal(NoContent, (await client.GetAsync("/api/auth/session")).StatusCode);
        Assert.Equal(Forbidden, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(Forbidden, (await client.GetAsync("/quizzes")).StatusCode);
        Assert.Equal(Forbidden, (await client.PostAsJsonAsync("/categories", new { name = "Other" })).StatusCode);
        var key = (await Body(await client.PostAsync("/api/auth/2fa/setup", null))).GetProperty("key").GetString()!;
        var enabled = await Body(await client.PostAsJsonAsync("/api/auth/2fa/enable", new { code = Totp(key) }));
        var recovery = new { code = enabled.GetProperty("recoveryCodes")[0].GetString(), recovery = true };
        await RefreshCsrfAsync(client);
        var me = await Body(await client.GetAsync("/api/auth/me"));
        Assert.Equal("SuperAdmin", me.GetProperty("role").GetString());
        Assert.False((await Body(await client.GetAsync("/api/auth/me/deletion"))).GetProperty("canDelete").GetBoolean());
        Assert.Equal(Forbidden, (await client.PostAsJsonAsync("/api/auth/me/delete",
            new { confirm = true, proof = new { password = Password } })).StatusCode);
        Assert.Equal(Forbidden, (await client.PostAsJsonAsync("/api/auth/2fa/disable", recovery)).StatusCode);
        Assert.Equal(AccountsConfiguration.OwnerId, me.GetProperty("id").GetGuid());
        using var member = await Browser();
        var memberId = await Signup(member, "candidate");
        var path = $"/api/admin/users/{memberId}/role";
        Assert.Equal(Forbidden, (await member.GetAsync(path)).StatusCode);
        Assert.Equal(Forbidden, (await member.PutAsJsonAsync(path, new { role = "Admin" })).StatusCode);
        Assert.Equal(BadRequest, (await client.PutAsJsonAsync(path, new { role = "SuperAdmin" })).StatusCode);
        Assert.Equal(NoContent, (await client.PutAsJsonAsync(path, new { role = "Admin" })).StatusCode);
        Assert.Equal(Unauthorized, (await member.GetAsync("/api/auth/me")).StatusCode);
        await RefreshCsrfAsync(member);
        await Login(member, "candidate@example.test", "setup");
        Assert.Equal(Forbidden, (await member.GetAsync(path)).StatusCode);
        var memberKey = (await Body(await member.PostAsync("/api/auth/2fa/setup", null))).GetProperty("key");
        await Body(await member.PostAsJsonAsync("/api/auth/2fa/enable", new { code = Totp(memberKey.GetString()!) }));
        await RefreshCsrfAsync(member);
        Assert.Equal(OK, (await member.GetAsync(path)).StatusCode);
        Assert.Equal(Forbidden, (await member.PutAsJsonAsync(path, new { role = "User" })).StatusCode);
        Assert.Equal(NoContent, (await client.PutAsJsonAsync(path, new { role = "User" })).StatusCode);
        Assert.Equal(Unauthorized, (await member.GetAsync(path)).StatusCode);
        Assert.Equal(NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
        await RefreshCsrfAsync(client);
        await Login(client, email, "2fa");
        Assert.Equal(OK, (await client.PostAsJsonAsync("/api/auth/2fa", recovery)).StatusCode);
        await Login(client, email, "2fa");
        Assert.Equal(Unauthorized, (await client.PostAsJsonAsync("/api/auth/2fa", recovery)).StatusCode);
    }

    [Fact]
    public async Task OptionalFactorSurvivesPasswordResetAndRejectsReplay()
    {
        using var client = await Browser();
        await Signup(client, "optional");
        var key = (await Body(await client.PostAsync("/api/auth/2fa/setup", null))).GetProperty("key").GetString()!;
        var code = Totp(key);
        var result = await Body(await client.PostAsJsonAsync("/api/auth/2fa/enable", new { code }));
        var codes = result.GetProperty("recoveryCodes");
        await RefreshCsrfAsync(client);
        const string email = "optional@example.test";
        var mail = await Body(await client.PostAsJsonAsync("/api/auth/forgot-password", new { email }));
        var reset = new { requestId = mail.GetProperty("requestId").GetGuid(),
            code = Mail.Codes[email], password = "Different-Secret-4" };
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/reset-password", reset)).StatusCode);
        await RefreshCsrfAsync(client);
        await Login(client, email, "2fa", reset.password);
        Assert.Equal(Unauthorized, (await client.PostAsJsonAsync("/api/auth/2fa", new { code })).StatusCode);
        await Body(await client.PostAsJsonAsync("/api/auth/2fa", new { code = codes[0].GetString(), recovery = true }));
        await RefreshCsrfAsync(client);
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/2fa/disable",
            new { code = codes[1].GetString(), recovery = true })).StatusCode);
        await RefreshCsrfAsync(client);
        await Login(client, email, password: reset.password);
    }

    // Test client acting as the user's Authenticator (RFC 6238).
    private static string Totp(string key)
    {
        var bits = string.Concat(key.Select(c =>
            Convert.ToString("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c), 2).PadLeft(5, '0')));
        var secret = bits.Chunk(8).Select(chunk => Convert.ToByte(new string(chunk), 2)).ToArray();
        Span<byte> time = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(time, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var mac = HMACSHA1.HashData(secret, time);
        var value = BinaryPrimitives.ReadInt32BigEndian(mac.AsSpan(mac[^1] & 15)) & int.MaxValue;
        return (value % 1_000_000).ToString("D6");
    }

    [Fact]
    public async Task GoogleBrowserFormRequiresMatchingCsrfAndUsesConfiguredCallback()
    {
        using var browser = await Browser();
        using var other = await Browser();
        const string path = "/api/auth/google/start/login";
        var token = browser.DefaultRequestHeaders.GetValues("X-CSRF-Token").Single();
        browser.DefaultRequestHeaders.Remove("X-CSRF-Token");
        FormUrlEncodedContent Form(string value) => new(new Dictionary<string, string>
            { ["__RequestVerificationToken"] = value });

        Assert.Equal(BadRequest, (await browser.PostAsync(path, null)).StatusCode);
        var foreign = other.DefaultRequestHeaders.GetValues("X-CSRF-Token").Single();
        Assert.Equal(BadRequest, (await browser.PostAsync(path, Form(foreign))).StatusCode);
        using var start = await browser.PostAsync(path, Form(token));
        Assert.Equal(Redirect, start.StatusCode);
        var parameters = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
        Assert.Equal("https://localhost/api/signin-google", parameters["redirect_uri"].ToString());
    }

    [Fact]
    public async Task GoogleForWebReturnsToFixedPageAndKeepsProfileInCookie()
    {
        using var client = await Browser();
        using var start = await client.PostAsync("/api/auth/google/start/register?web=true", null);
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();
        using var callback = await client.GetAsync("/api/signin-google?code=test&state=" + Uri.EscapeDataString(state));
        Assert.Equal(Redirect, callback.StatusCode);
        Assert.Equal("/auth/google", callback.Headers.Location!.OriginalString);
        var result = await Body(await client.GetAsync("/api/auth/google/result"));
        Assert.Equal("register", result.GetProperty("mode").GetString());
        Assert.False(result.TryGetProperty("email", out _));
    }

    private static async Task Google(HttpClient client, string mode)
    {
        var start = await client.PostAsync("/api/auth/google/start/" + mode, null);
        Assert.Equal(Redirect, start.StatusCode);
        var parameters = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
        Assert.DoesNotContain("gmail", parameters["scope"].ToString(), StringComparison.OrdinalIgnoreCase);
        var state = parameters["state"].ToString();
        var callback = await client.GetAsync("/api/signin-google?code=test&state=" + Uri.EscapeDataString(state));
        Assert.Equal(Redirect, callback.StatusCode);
        Assert.Equal("/api/auth/google/result", callback.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task GoogleRegistrationAndSignInUseOneProfile()
    {
        using var client = await Browser();
        var profile = new { firstName = "First", lastName = "Last", nickname = "Google", profileType = "Teacher" };
        await Google(client, "register");
        await Body(await client.PostAsJsonAsync("/api/auth/google/complete", profile));
        await RefreshCsrfAsync(client);
        var me = await Body(await client.GetAsync("/api/auth/me"));
        Assert.Equal("User", me.GetProperty("role").GetString());
        Assert.Equal(Conflict, (await Register(client, "google@example.test", "duplicate")).StatusCode);
        await Google(client, "register");
        Assert.Equal(Conflict, (await client.PostAsJsonAsync("/api/auth/google/complete", profile)).StatusCode);
        await Google(client, "login");
        await Body(await client.PostAsync("/api/auth/google/complete", null));
        var next = await Body(await client.GetAsync("/api/auth/me"));
        Assert.Equal(me.GetProperty("id").GetGuid(), next.GetProperty("id").GetGuid());

        var credentials = new { password = Password };
        Assert.Equal(Unauthorized, (await client.PostAsJsonAsync("/api/auth/google/unlink", credentials)).StatusCode);
        await Google(client, "password");
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/google/password", credentials)).StatusCode);
        await RefreshCsrfAsync(client);
        await Login(client, "google@example.test");
        var passwordProfile = await Body(await client.GetAsync("/api/auth/me"));
        Assert.Equal(me.GetProperty("id").GetGuid(), passwordProfile.GetProperty("id").GetGuid());
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/google/unlink", credentials)).StatusCode);
        await RefreshCsrfAsync(client);
        await Google(client, "login");
        Assert.Equal(Unauthorized, (await client.PostAsync("/api/auth/google/complete", null)).StatusCode);
        await Login(client, "google@example.test");
        await Google(client, "link");
        Assert.Equal(NoContent, (await client.PostAsync("/api/auth/google/complete", null)).StatusCode);
        await Google(client, "email-change");
        var proof = new { };
        const string newEmail = "linked@example.test";
        var request = await Body(await client.PostAsJsonAsync("/api/auth/me/email", new { newEmail, proof }));
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/me/email/confirm", new {
            requestId = request.GetProperty("requestId").GetGuid(),
            oldCode = Mail.Codes["google@example.test"], newCode = Mail.Codes[newEmail]
        })).StatusCode);
        await RefreshCsrfAsync(client);
        await Google(client, "login");
        await Body(await client.PostAsync("/api/auth/google/complete", null));
        await RefreshCsrfAsync(client);
        var linked = await Body(await client.GetAsync("/api/auth/me"));
        Assert.Equal(newEmail, linked.GetProperty("email").GetString());
        Assert.True(linked.GetProperty("googleLinked").GetBoolean());
        await Google(client, "delete");
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/me/delete", new { confirm = true, proof })).StatusCode);
        await RefreshCsrfAsync(client);
        await Google(client, "restore");
        Assert.Equal(NoContent, (await client.PostAsJsonAsync("/api/auth/restore", new { proof })).StatusCode);
        await Login(client, newEmail);
        Assert.Equal(me.GetProperty("id").GetGuid(), (await Body(await client.GetAsync("/api/auth/me"))).GetProperty("id").GetGuid());
    }
}
