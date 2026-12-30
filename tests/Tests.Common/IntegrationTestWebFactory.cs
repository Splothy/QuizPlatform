using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Application.Common.Interfaces.Services;
using Application.Accounts;
using Application.Quizzes.Editor;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tests.Common;

public sealed class IntegrationTestWebFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public string CleanupSecret { get; } = Guid.NewGuid().ToString("N");
    // Share only within this test run, including restarts of the isolated Kestrel process.
    public static string KeyCertificate { get; } = CreateKeyCertificate();

    private static string CreateKeyCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Quiz Tests", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Pfx));
    }

    public bool SeedOnly { get; set; }

    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18.3")
        .WithDatabase("quizplatform_tests")
        .Build();

    Task IAsyncLifetime.InitializeAsync() => postgres.StartAsync();

    public Task<long?> PostgresPeakBytesAsync() => PostgresMemoryAsync(true);

    public async Task<long?> PostgresMemoryAsync(bool peak = false)
    {
        string[] files = peak
            ? ["/sys/fs/cgroup/memory.peak", "/sys/fs/cgroup/memory/memory.max_usage_in_bytes"]
            : ["/sys/fs/cgroup/memory.current", "/sys/fs/cgroup/memory/memory.usage_in_bytes"];
        foreach (var file in files)
        {
            var result = await postgres.ExecAsync(["cat", file]);
            if (result.ExitCode == 0 && long.TryParse(result.Stdout, out var bytes)) return bytes;
        }
        return null;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.UseSetting("Cleanup:Secret", CleanupSecret);
        builder.UseSetting("DataProtection:Certificate", KeyCertificate);
        builder.UseSetting("Cors:AllowedOrigins:0", "https://localhost");
        builder.UseSetting("Proxy:KnownProxies:0", "192.0.2.253");
        builder.UseSetting("Google:ClientId", "test-client");
        builder.UseSetting("Google:ClientSecret", "test-secret");
        builder.UseSetting("Google:PublicOrigin", "https://localhost");
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = TestConnectionString()
            }));
        builder.ConfigureTestServices(services =>
        {
            // In process audits the separate API owns all background work on this database.
            if (SeedOnly) services.RemoveAll<IHostedService>();
            services.AddHttpContextAccessor();
            services.RemoveAll<IAccountEmail>();
            services.AddSingleton<TestAccountEmail>();
            services.AddSingleton<IAccountEmail>(provider => provider.GetRequiredService<TestAccountEmail>());
            services.PostConfigure<GoogleOptions>("Google", options =>
                options.Backchannel = new HttpClient(new TestGoogleHandler()));

            services.RemoveAll<INotificationService>();
            services.AddSingleton<TestNotificationService>();
            services.AddSingleton<INotificationService>(provider =>
                provider.GetRequiredService<TestNotificationService>());

            services.RemoveAll<IMediaStore>();
            services.AddSingleton<TestMediaStore>();
            services.AddSingleton<IMediaStore>(provider => provider.GetRequiredService<TestMediaStore>());

            services.RemoveAll<IFileStorage>();
            services.AddSingleton<TestFileStorage>();
            services.AddSingleton<IFileStorage>(provider =>
                provider.GetRequiredService<TestFileStorage>());
        });
    }

    public string TestConnectionString()
    {
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(postgres.GetConnectionString());
        if (int.TryParse(Environment.GetEnvironmentVariable("QUIZ_TEST_POOL"), out var size) && size is > 0 and <= 100)
            connection.MaxPoolSize = size;
        if (Environment.GetEnvironmentVariable("QUIZ_TEST_PREPARE") == "1") connection.MaxAutoPrepare = 32;
        return connection.ConnectionString;
    }

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }
}
