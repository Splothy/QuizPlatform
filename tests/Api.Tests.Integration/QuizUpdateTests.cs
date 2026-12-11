using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Dtos.Quizzes;
using Domain.Quizzes;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tests.Common;
using Tests.Data.Categories;
using Tests.Data.Quizzes;
using Xunit;

namespace Api.Tests.Integration;

public sealed class QuizUpdateTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private readonly Domain.Categories.Category history = CategoriesTestData.Create("History");
    private readonly Domain.Categories.Category geography = CategoriesTestData.Create("Geography");
    private readonly Domain.Categories.Category science = CategoriesTestData.Create("Science");
    private Quiz original = null!;
    private Quiz other = null!;
    private bool databaseInitialized;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        databaseInitialized = true;
        original = QuizzesTestData.Create(
            "Original Quiz", "Original description", QuizSettings.New(30, false, true), history.Id, geography.Id);
        other = QuizzesTestData.Create("Other Quiz", "Another description", QuizSettings.Empty(), science.Id);
        DbContext.Categories.AddRange(history, geography, science);
        DbContext.Quizzes.AddRange(original, other);
        await DbContext.SaveChangesAsync();
    }

    [Fact]
    public async Task UpdatesFieldsJsonSettingsAndCategoryLinks()
    {
        // Arrange
        var request = ValidRequest();

        // Act
        using var response = await Client.PutAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await response.Content.ReadFromJsonAsync<QuizDto>();
        updated.Should().NotBeNull();
        updated!.Id.Should().Be(original.Id.Value);
        updated.Title.Should().Be(request.Title);
        updated.Description.Should().Be(request.Description);
        updated.CategoryIds.Should().BeEquivalentTo(new[] { geography.Id.Value, science.Id.Value });
        updated.Settings.Should().Be(request.Settings);

        var stored = await LoadOriginalAsync();
        stored.Title.Should().Be(request.Title);
        stored.Description.Should().Be(request.Description);
        stored.CreatedAt.Should().BeCloseTo(original.CreatedAt, TimeSpan.FromMicroseconds(1));
        stored.UpdatedAt.Should().NotBeNull();
        stored.UpdatedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
        stored.UpdatedAt.Value.Should().BeOnOrAfter(stored.CreatedAt);
        QuizSettingsDto.FromDomainModel(stored.Settings).Should().Be(request.Settings);
        stored.QuizCategories.Select(link => link.CategoryId)
            .Should().BeEquivalentTo(new[] { geography.Id, science.Id });
    }

    [Fact]
    public async Task AllowsOwnTitleAndReplacesOmittedSettingsWithEmptySettings()
    {
        // Arrange
        var request = ValidRequest() with { Title = original.Title, Settings = null };

        // Act
        using var response = await Client.PutAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var stored = await LoadOriginalAsync();
        stored.Title.Should().Be(original.Title);
        QuizSettingsDto.FromDomainModel(stored.Settings).Should().Be(new QuizSettingsDto(null, null, null));
    }

    [Fact]
    public async Task ReturnsNotFoundForUnknownQuiz()
    {
        // Arrange
        var request = ValidRequest() with { Id = Guid.NewGuid() };

        // Act
        using var response = await Client.PutAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await AssertOriginalIsUnchangedAsync();
    }

    [Fact]
    public async Task ReturnsAllMissingCategoryIdsAndLeavesQuizUnchanged()
    {
        // Arrange
        Guid[] missingIds = [Guid.NewGuid(), Guid.NewGuid()];
        var request = ValidRequest() with { CategoryIds = [geography.Id.Value, ..missingIds] };

        // Act
        using var response = await Client.PutAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        var missing = (JsonElement)problem!.Extensions["missingCategoryIds"]!;
        missing.Deserialize<Guid[]>().Should().BeEquivalentTo(missingIds);
        await AssertOriginalIsUnchangedAsync();
    }

    [Fact]
    public async Task ReturnsConflictWhenTitleBelongsToAnotherQuiz()
    {
        // Arrange
        var request = ValidRequest() with { Title = other.Title };

        // Act
        using var response = await Client.PutAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await AssertOriginalIsUnchangedAsync();
    }

    [Fact]
    public async Task ReturnsValidationProblemForInvalidUpdate()
    {
        // Arrange
        var request = ValidRequest() with { Id = Guid.Empty, Title = "x", CategoryIds = [Guid.Empty] };

        // Act
        using var response = await Client.PutAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Errors.Keys.Should().Contain(new[] { "Id", "Title", "CategoryIds[0]" });
        await AssertOriginalIsUnchangedAsync();
    }

    [Fact]
    public async Task RollsBackFieldsSettingsAndCategoryLinksWhenCommitFails()
    {
        // Arrange
        await DbContext.Database.ExecuteSqlRawAsync("""
            CREATE SEQUENCE quiz_update_commit_probe;
            CREATE FUNCTION reject_quiz_update_at_commit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                PERFORM nextval('quiz_update_commit_probe');
                RAISE EXCEPTION 'Forced quiz update failure at commit';
            END;
            $$;
            CREATE CONSTRAINT TRIGGER reject_quiz_update_at_commit
                AFTER UPDATE ON quizzes DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW WHEN (NEW.title = 'Force rollback')
                EXECUTE FUNCTION reject_quiz_update_at_commit();
            """);

        try
        {
            var request = ValidRequest() with { Title = "Force rollback" };

            // Act
            using var response = await Client.PutAsJsonAsync("/quizzes", request);

            // Assert
            response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
            // PostgreSQL sequences retain increments even when a transaction rolls back.
            var commitWasAttempted = await DbContext.Database
                .SqlQueryRaw<bool>("SELECT is_called AS \"Value\" FROM quiz_update_commit_probe")
                .SingleAsync();
            commitWasAttempted.Should().BeTrue();
            await AssertOriginalIsUnchangedAsync();
        }
        finally
        {
            await DbContext.Database.ExecuteSqlRawAsync("""
                DROP TRIGGER reject_quiz_update_at_commit ON quizzes;
                DROP FUNCTION reject_quiz_update_at_commit();
                DROP SEQUENCE quiz_update_commit_probe;
                """);
        }
    }

    private UpdateQuizDto ValidRequest() => new(
        original.Id.Value, "Updated Quiz", "Updated description",
        [geography.Id.Value, science.Id.Value, geography.Id.Value],
        new QuizSettingsDto(60, true, false));

    private Task<Quiz> LoadOriginalAsync() => DbContext.Quizzes.AsNoTracking()
        .Include(quiz => quiz.QuizCategories)
        .SingleAsync(quiz => quiz.Id == original.Id);

    private async Task AssertOriginalIsUnchangedAsync()
    {
        var stored = await LoadOriginalAsync();
        stored.Title.Should().Be(original.Title);
        stored.Description.Should().Be(original.Description);
        stored.CreatedAt.Should().BeCloseTo(original.CreatedAt, TimeSpan.FromMicroseconds(1));
        stored.UpdatedAt.Should().BeNull();
        QuizSettingsDto.FromDomainModel(stored.Settings).Should().Be(QuizSettingsDto.FromDomainModel(original.Settings));
        stored.QuizCategories.Select(link => link.CategoryId)
            .Should().BeEquivalentTo(new[] { history.Id, geography.Id });
    }

    public override async Task DisposeAsync()
    {
        try
        {
            if (databaseInitialized)
            {
                await DbContext.Quizzes.ExecuteDeleteAsync();
                await DbContext.Categories.ExecuteDeleteAsync();
            }
        }
        finally
        {
            await base.DisposeAsync();
        }
    }
}
