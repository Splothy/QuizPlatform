using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Dtos.Quizzes;
using Domain.Categories;
using Domain.Quizzes;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Tests.Data.Categories;
using Tests.Data.Quizzes;
using Xunit;

namespace Api.Tests.Integration;

public sealed class QuizzesControllerTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private readonly Category history = CategoriesTestData.Create("History");
    private readonly Category geography = CategoriesTestData.Create("Geography");
    private bool databaseInitialized;

    private TestNotificationService Notifications => Factory.Services.GetRequiredService<TestNotificationService>();

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        databaseInitialized = true;
        Notifications.Reset();
        DbContext.Categories.AddRange(history, geography);
        await DbContext.SaveChangesAsync();
    }

    [Fact]
    public async Task QuizListShowsCategories()
    {
        // Arrange
        var quiz = QuizzesTestData.Create(
            "Mixed Quiz", "Questions about history and geography", QuizSettings.Empty(), history.Id, geography.Id);
        DbContext.Quizzes.Add(quiz);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.GetAsync("/quizzes");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var quizzes = await response.Content.ReadFromJsonAsync<QuizListItemDto[]>();
        var listed = quizzes.Should().ContainSingle(item => item.Id == quiz.Id.Value).Which;
        listed.Categories.Select(category => category.Id)
            .Should().BeEquivalentTo(new[] { history.Id.Value, geography.Id.Value });
    }

    [Fact]
    public async Task CreateQuizSavesSettingsAndCategories()
    {
        // Arrange
        var request = ValidCreateRequest() with { CategoryIds = [history.Id.Value, geography.Id.Value] };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<QuizDto>();
        created.Should().NotBeNull();

        var id = new QuizId(created!.Id);
        var stored = await LoadQuizWithCategoriesAsync(id);
        stored.Title.Should().Be(request.Title);
        stored.Description.Should().Be(request.Description);
        QuizSettingsDto.FromDomainModel(stored.Settings).Should().Be(request.Settings);
        stored.QuizCategories.Select(link => link.CategoryId.Value).Should().BeEquivalentTo(request.CategoryIds);
    }

    [Fact]
    public async Task CreateQuizReturns404ForMissingCategory()
    {
        // Arrange
        var missingCategoryId = Guid.NewGuid();
        var request = ValidCreateRequest() with { CategoryIds = [history.Id.Value, missingCategoryId] };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        var missingIds = (JsonElement)problem!.Extensions["missingCategoryIds"]!;
        missingIds.Deserialize<Guid[]>().Should().Equal(missingCategoryId);
    }

    [Fact]
    public async Task CreateQuizReturns409ForSameTitle()
    {
        // Arrange
        var request = ValidCreateRequest();
        var existing = QuizzesTestData.Create(
            request.Title, request.Description, request.Settings.ToDomainModel(), history.Id);
        DbContext.Quizzes.Add(existing);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreateQuizReturns400ForShortTitle()
    {
        // Arrange
        var request = ValidCreateRequest() with { Title = "ab" };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Errors.Should().ContainKey(nameof(CreateQuizDto.Title));
    }

    [Fact]
    public async Task UpdateQuizSavesNewSettingsAndCategories()
    {
        // Arrange
        var science = CategoriesTestData.Create("Science");
        var original = QuizzesTestData.Create(
            "Original Quiz", "Original description", QuizSettings.New(30, false, true), history.Id, geography.Id);
        DbContext.Categories.Add(science);
        DbContext.Quizzes.Add(original);
        await DbContext.SaveChangesAsync();
        var request = CreateUpdateRequest(original.Id.Value, geography.Id.Value, science.Id.Value);

        // Act
        using var response = await Client.PutAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var stored = await LoadQuizWithCategoriesAsync(original.Id);
        stored.Title.Should().Be(request.Title);
        stored.Description.Should().Be(request.Description);
        QuizSettingsDto.FromDomainModel(stored.Settings).Should().Be(request.Settings);
        stored.QuizCategories.Select(link => link.CategoryId.Value).Should().BeEquivalentTo(request.CategoryIds);
    }

    [Fact]
    public async Task UpdateQuizReturns404ForMissingCategory()
    {
        // Arrange
        var quiz = QuizzesTestData.Create("History Quiz", "Questions about history", QuizSettings.Empty(), history.Id);
        DbContext.Quizzes.Add(quiz);
        await DbContext.SaveChangesAsync();
        var missingCategoryId = Guid.NewGuid();
        var request = CreateUpdateRequest(quiz.Id.Value, history.Id.Value, missingCategoryId);

        // Act
        using var response = await Client.PutAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UpdateQuizReturns404ForMissingQuiz()
    {
        // Arrange
        var request = CreateUpdateRequest(Guid.NewGuid(), history.Id.Value);

        // Act
        using var response = await Client.PutAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeleteQuizRemovesImageRowsAndCategoryLinks()
    {
        // Arrange
        var quiz = QuizzesTestData.Create(
            "History Quiz", "Questions about history", QuizSettings.Empty(), history.Id, geography.Id);
        var image = QuizImagesTestData.Create(quiz.Id, "cover.png");
        DbContext.Quizzes.Add(quiz);
        DbContext.QuizImages.Add(image);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.DeleteAsync($"/quizzes/{quiz.Id.Value}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DbContext.Quizzes.AnyAsync(item => item.Id == quiz.Id)).Should().BeFalse();
        (await DbContext.QuizCategories.AnyAsync(link => link.QuizId == quiz.Id)).Should().BeFalse();
        (await DbContext.QuizImages.AnyAsync(item => item.QuizId == quiz.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteQuizReturns404ForMissingQuiz()
    {
        // Arrange
        var missingId = Guid.NewGuid();

        // Act
        using var response = await Client.DeleteAsync($"/quizzes/{missingId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private CreateQuizDto ValidCreateRequest() => new(
        "History Quiz", "Questions about history", [history.Id.Value], new QuizSettingsDto(30, false, true));

    private static UpdateQuizDto CreateUpdateRequest(Guid id, params Guid[] categoryIds) => new(
        id, "Updated Quiz", "Updated description", categoryIds, new QuizSettingsDto(60, true, false));

    private Task<Quiz> LoadQuizWithCategoriesAsync(QuizId id) => DbContext.Quizzes.AsNoTracking()
        .Include(quiz => quiz.QuizCategories)
        .SingleAsync(quiz => quiz.Id == id);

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
