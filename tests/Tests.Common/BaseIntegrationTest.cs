using Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

using System.Net.Http.Json;
using System.Text.Json;
using Infrastructure.Identity;
using Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Tests.Common;

public abstract class BaseIntegrationTest(IntegrationTestWebFactory factory)
    : IClassFixture<IntegrationTestWebFactory>, IAsyncLifetime
{
    private AsyncServiceScope? scope;
    private HttpClient? client;

    protected IntegrationTestWebFactory Factory { get; } = factory;

    protected HttpClient Client => client
        ?? throw new InvalidOperationException("The integration test has not been initialized.");

    protected ApplicationDbContext DbContext => scope?.ServiceProvider.GetRequiredService<ApplicationDbContext>()
        ?? throw new InvalidOperationException("The integration test has not been initialized.");

    public virtual async Task InitializeAsync()
    {
        client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        scope = Factory.Services.CreateAsyncScope();
        await LoginOwnerAsync(client);
    }

    protected async Task LoginOwnerAsync(HttpClient http)
    {
        const string email = "owner@example.test";
        const string password = "Test-login-only-652!";
        await using var setupScope = Factory.Services.CreateAsyncScope();
        var services = setupScope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var users = services.GetRequiredService<UserManager<Account>>();
        var owner = await db.Users.SingleAsync(u => u.Id == AccountsConfiguration.OwnerId);
        if (owner.Email == null)
        {
            await services.GetRequiredService<OwnerSetup>()
                .InitializeAsync(email, password, "owner", CancellationToken.None);
            await users.ResetAuthenticatorKeyAsync(owner);
            await users.SetTwoFactorEnabledAsync(owner, true);
        }

        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(owner, 1);
        await RefreshCsrfAsync(http);
        using var login = await http.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        await RefreshCsrfAsync(http);
        using var factor = await http.PostAsJsonAsync("/api/auth/2fa",
            new { code = codes!.Single(), recovery = true });
        factor.EnsureSuccessStatusCode();
        await RefreshCsrfAsync(http);
    }

    public static async Task RefreshCsrfAsync(HttpClient http)
    {
        var response = await http.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        http.DefaultRequestHeaders.Remove("X-CSRF-Token");
        http.DefaultRequestHeaders.Add("X-CSRF-Token", response.GetProperty("token").GetString());
    }

    public virtual async Task DisposeAsync()
    {
        client?.Dispose();
        if (scope is { } databaseScope)
        {
            await databaseScope.DisposeAsync();
        }
    }
}
