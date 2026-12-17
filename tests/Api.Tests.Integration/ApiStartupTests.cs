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
    public async Task PublicDemoAllowsQuizCreationAndReadingButBlocksOtherWrites()
    {
        // Arrange
        await using var demo = Factory.WithWebHostBuilder(builder => builder.UseSetting("PublicDemo", "true"));
        using var client = demo.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var request = new
        {
            title = "Demo Quiz",
            description = "Questions for the demo",
            categoryIds = new[] { category.Id.Value },
            settings = new { timeLimitSeconds = 30 }
        };

        // Act
        using var response = await client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var details = await client.GetAsync(response.Headers.Location);
        details.StatusCode.Should().Be(HttpStatusCode.OK);
        using var deleted = await client.DeleteAsync(response.Headers.Location);
        deleted.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var categoryWrite = await client.PostAsJsonAsync("/categories", new { name = "New" });
        categoryWrite.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var cleanup = await Client.DeleteAsync(response.Headers.Location);
        cleanup.StatusCode.Should().Be(HttpStatusCode.NoContent);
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
