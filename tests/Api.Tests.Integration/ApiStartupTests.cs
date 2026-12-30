using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domain.Categories;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Tests.Common;
using Tests.Data.Categories;
using Xunit;

namespace Api.Tests.Integration;

public sealed class ApiStartupTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private readonly Category category = CategoriesTestData.Create("History");
    private bool categoryWasSeeded;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        DbContext.Categories.Add(category);
        await DbContext.SaveChangesAsync();
        categoryWasSeeded = true;
    }

    [Fact]
    public async Task StartsApiAndAppliesInitialMigrationToPostgreSql()
    {
        // Arrange
        // InitializeAsync starts the API and seeds a category.

        // Act
        using var response = await Client.GetAsync("/openapi/v1.json");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DbContext.Database.GetAppliedMigrationsAsync())
            .Should().Contain(migration => migration.EndsWith("_Initial", StringComparison.Ordinal));
        var storedCategory = await DbContext.Categories.AsNoTracking()
            .SingleAsync(item => item.Id == category.Id);
        storedCategory.Name.Should().Be(category.Name);
    }

    [Fact]
    public async Task ReadinessChecksStorageWithoutSessionOrDiagnostics()
    {
        using var guest = Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        const string path = "/health/ready";
        using var ready = await guest.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.True(ready.Headers.CacheControl?.NoStore);
        Assert.False(ready.Headers.Contains("Set-Cookie"));
        Assert.Empty(await ready.Content.ReadAsByteArrayAsync());

        await using (var barrier = await DbContext.Database.BeginTransactionAsync())
        {
            await DbContext.Database.ExecuteSqlRawAsync("LOCK TABLE platform_settings IN ACCESS EXCLUSIVE MODE");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var unavailable = await Client.GetAsync(path, timeout.Token);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.Empty(await unavailable.Content.ReadAsByteArrayAsync());
        }
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task RenderUsesHttpsOnlyForItsPublicHostAndOneHttpsHeader()
    {
        const string host = "example.onrender.com";
        await using var render = Factory.WithWebHostBuilder(builder => builder
            .UseSetting("RENDER", "true")
            .UseSetting("RENDER_EXTERNAL_HOSTNAME", host));
        using var browser = render.CreateClient(new() { AllowAutoRedirect = false });
        foreach (var (target, scheme, expected) in new[]
        {
            (host, "https", HttpStatusCode.Unauthorized),
            (host, "http", HttpStatusCode.Forbidden),
            (host, "https,http", HttpStatusCode.Forbidden),
            ("other.example", "https", HttpStatusCode.Forbidden)
        })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://{target}/hubs/live");
            request.Headers.Add("Origin", "https://localhost");
            request.Headers.Add("X-Forwarded-Proto", scheme);
            using var response = await browser.SendAsync(request);
            Assert.Equal(expected, response.StatusCode);
        }
    }

    [Fact]
    public async Task KeyRingIsEncryptedAndProductionRequiresProtection()
    {
        var keys = await DbContext.DataProtectionKeys.Select(k => k.Xml).ToListAsync();
        Assert.NotEmpty(keys);
        Assert.All(keys, xml => Assert.Contains("encryptedSecret", xml));

        await using var missing = Factory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Production").UseSetting("DataProtection:Certificate", ""));
        var error = Assert.Throws<InvalidOperationException>(() => missing.CreateClient());
        Assert.Contains("DataProtection:Certificate", error.Message);
    }

    [Fact]
    public async Task GoogleCallbackPreservesConfiguredDevelopmentPortBehindProxy()
    {
        await using var local = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Google:PublicOrigin", "https://localhost:7015"));
        using var browser = local.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await RefreshCsrfAsync(browser);
        using var start = await browser.PostAsync("/api/auth/google/start/login", null);
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(start.Headers.Location!.Query);
        Assert.Equal("https://localhost:7015/api/signin-google", query["redirect_uri"].ToString());
    }

    [Fact]
    public async Task RejectsWildcardOriginAtStartup()
    {
        await using var invalid = Factory.WithWebHostBuilder(builder => builder.UseSetting("Cors:AllowedOrigins:0", "*"));
        var error = Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => invalid.CreateClient());
        Assert.Contains("Cors:AllowedOrigins", error.Message);
    }

    [Fact]
    public async Task BrowserPolicyUsesExplicitOriginsAndNoCrossSiteCredentials()
    {
        foreach (var origin in new[] { "https://localhost", "https://other.example", "null" })
        {
            using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/auth/login");
            preflight.Headers.Add("Origin", origin);
            preflight.Headers.Add("Access-Control-Request-Method", "POST");
            preflight.Headers.Add("Access-Control-Request-Headers", "X-CSRF-Token, Content-Type");
            using var response = await Client.SendAsync(preflight);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
            if (origin == "https://localhost")
                Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            else
                Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        }
    }

    [Fact]
    public async Task OldPublicDemoSettingCannotExposePrivateQuizzes()
    {
        await using var demo = Factory.WithWebHostBuilder(builder => builder.UseSetting("PublicDemo", "true"));
        using var client = demo.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        using var response = await client.PostAsJsonAsync("/quizzes", new { title = "Demo Quiz" });
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var details = await client.GetAsync("/quizzes");
        details.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DocumentsRequiredQuizSettingsAndGroupsImageUploadUnderQuizImages()
    {
        // Arrange
        const string openApiPath = "/openapi/v1.json";

        // Act
        using var response = await Client.GetAsync(openApiPath);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var createQuizSchema = root.GetProperty("components").GetProperty("schemas").GetProperty("CreateQuizDto");
        createQuizSchema.GetProperty("required").EnumerateArray().Select(item => item.GetString())
            .Should().Contain("settings");
        var settingsSchema = createQuizSchema.GetProperty("properties").GetProperty("settings");
        settingsSchema.GetProperty("$ref").GetString().Should().Be("#/components/schemas/QuizSettingsDto");

        var uploadOperation = root.GetProperty("paths").GetProperty("/quizzes/{quizId}/images").GetProperty("post");
        uploadOperation.GetProperty("tags").EnumerateArray().Select(item => item.GetString())
            .Should().Equal("QuizImages");
    }

    public override async Task DisposeAsync()
    {
        try
        {
            if (categoryWasSeeded)
            {
                DbContext.Categories.Remove(category);
                await DbContext.SaveChangesAsync();
            }
        }
        finally
        {
            await base.DisposeAsync();
        }
    }
}
