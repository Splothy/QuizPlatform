using Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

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

    public virtual Task InitializeAsync()
    {
        client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        scope = Factory.Services.CreateAsyncScope();
        return Task.CompletedTask;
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
