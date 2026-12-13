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
    public async Task ReturnsAnEmptyListWhenThereAreNoQuizzes()
    {
        // Arrange
        // InitializeAsync seeds categories and leaves the quiz table empty.

        // Act
        using var response = await Client.GetAsync("/quizzes");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<QuizListItemDto[]>()).Should().BeEmpty();
    }

    [Fact]
    public async Task ListsQuizzesWithTheirAssignedCategories()
    {
        // Arrange
        var settings = QuizSettings.New(45, true, false);
        var mixed = QuizzesTestData.Create(
            "Mixed Quiz", "Questions about history and geography", settings, history.Id, geography.Id);
        var geographyOnly = QuizzesTestData.Create(
            "Geography Quiz", "Questions about geography", QuizSettings.Empty(), geography.Id);
        DbContext.Quizzes.AddRange(mixed, geographyOnly);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.GetAsync("/quizzes");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var quizzes = await response.Content.ReadFromJsonAsync<QuizListItemDto[]>();
        quizzes.Should().NotBeNull();
        quizzes!.Select(quiz => quiz.Id).Should().Equal(geographyOnly.Id.Value, mixed.Id.Value);

        var listedMixed = quizzes.Single(quiz => quiz.Id == mixed.Id.Value);
        listedMixed.Title.Should().Be(mixed.Title);
        listedMixed.Description.Should().Be(mixed.Description);
        listedMixed.Settings.Should().Be(new QuizSettingsDto(45, true, false));
        listedMixed.Categories.Select(category => (category.Id, category.Name))
            .Should().BeEquivalentTo(new[] { (history.Id.Value, history.Name), (geography.Id.Value, geography.Name) });

        var listedGeography = quizzes.Single(quiz => quiz.Id == geographyOnly.Id.Value);
        listedGeography.Categories.Should().ContainSingle()
            .Which.Id.Should().Be(geography.Id.Value);
    }

    [Fact]
    public async Task GetsQuizByIdWithSettingsAndAssignedCategories()
    {
        // Arrange
        var settings = QuizSettings.New(45, true, false);
        var quiz = QuizzesTestData.Create(
            "Mixed Quiz", "Questions about history and geography", settings, history.Id, geography.Id);
        var otherQuiz = QuizzesTestData.Create(
            "Another Quiz", "Other questions", QuizSettings.Empty(), history.Id);
        DbContext.Quizzes.AddRange(quiz, otherQuiz);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.GetAsync($"/quizzes/{quiz.Id.Value}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var details = await response.Content.ReadFromJsonAsync<QuizListItemDto>();
        details.Should().NotBeNull();
        details!.Id.Should().Be(quiz.Id.Value);
        details.Title.Should().Be(quiz.Title);
        details.Description.Should().Be(quiz.Description);
        details.CreatedAt.Should().BeCloseTo(quiz.CreatedAt, TimeSpan.FromMicroseconds(1));
        details.UpdatedAt.Should().BeNull();
        details.Settings.Should().Be(new QuizSettingsDto(45, true, false));
        details.Categories.Select(category => (category.Id, category.Name))
            .Should().BeEquivalentTo(new[] { (history.Id.Value, history.Name), (geography.Id.Value, geography.Name) });
    }

    [Fact]
    public async Task GetByIdReturnsNotFoundForUnknownQuiz()
    {
        // Arrange
        var id = Guid.NewGuid();

        // Act
        using var response = await Client.GetAsync($"/quizzes/{id}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Detail.Should().Contain(id.ToString());
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("not-a-guid")]
    public async Task GetByIdReturnsBadRequestForInvalidQuizId(string id)
    {
        // Arrange
        var path = $"/quizzes/{id}";

        // Act
        using var response = await Client.GetAsync(path);

        // Assert
        await AssertValidationProblemAsync(response, "id");
    }

    [Fact]
    public async Task CreatesQuizWithCategoryLinksAndJsonSettingsBeforeNotifying()
    {
        // Arrange
        var settings = new QuizSettingsDto(30, false, true);
        var request = ValidRequest() with
        {
            CategoryIds = [history.Id.Value, geography.Id.Value, history.Id.Value],
            Settings = settings
        };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<QuizDto>();
        created.Should().NotBeNull();
        created!.Id.Should().NotBeEmpty();
        created.Title.Should().Be(request.Title);
        created.Description.Should().Be(request.Description);
        created.Settings.Should().Be(settings);
        created.CategoryIds.Should().BeEquivalentTo(new[] { history.Id.Value, geography.Id.Value });

        var location = response.Headers.Location;
        location.Should().NotBeNull();
        location!.AbsolutePath.Should().Be($"/quizzes/{created.Id}");
        using var detailsResponse = await Client.GetAsync(location);
        detailsResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var details = await detailsResponse.Content.ReadFromJsonAsync<QuizListItemDto>();
        details.Should().NotBeNull();
        details!.Id.Should().Be(created.Id);

        var id = new QuizId(created.Id);
        var quiz = await DbContext.Quizzes.AsNoTracking().Include(item => item.QuizCategories)
            .SingleAsync(item => item.Id == id);
        quiz.Title.Should().Be(request.Title);
        quiz.Description.Should().Be(request.Description);
        quiz.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
        quiz.UpdatedAt.Should().BeNull();
        QuizSettingsDto.FromDomainModel(quiz.Settings).Should().Be(settings);
        quiz.QuizCategories.Select(link => link.CategoryId)
            .Should().BeEquivalentTo(new[] { history.Id, geography.Id });
        Notifications.Notifications.Should().ContainSingle()
            .Which.Should().Be(new TestQuizCreatedNotification(id, quiz.Title, WasPersisted: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturnsValidationProblemForMissingOrNullSettings(bool sendNullSettings)
    {
        // Arrange
        var request = new Dictionary<string, object?>
        {
            ["title"] = "History Quiz",
            ["description"] = "Questions about history",
            ["categoryIds"] = new[] { history.Id.Value }
        };
        if (sendNullSettings)
        {
            request["settings"] = null;
        }

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        await AssertValidationProblemAsync(response, "Settings");
        await AssertNoQuizWasCreatedAsync();
    }

    [Fact]
    public async Task ReturnsEveryMissingCategoryIdWithoutCreatingQuiz()
    {
        // Arrange
        var firstMissing = Guid.NewGuid();
        var secondMissing = Guid.NewGuid();
        var request = ValidRequest() with { CategoryIds = [firstMissing, history.Id.Value, secondMissing] };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        var missingIds = (JsonElement)problem!.Extensions["missingCategoryIds"]!;
        missingIds.Deserialize<Guid[]>().Should().BeEquivalentTo(new[] { firstMissing, secondMissing });
        await AssertNoQuizWasCreatedAsync();
    }

    [Fact]
    public async Task ReturnsConflictForDuplicateTitleWithoutNotifyingAgain()
    {
        // Arrange
        var request = ValidRequest();
        using var first = await Client.PostAsJsonAsync("/quizzes", request);
        first.StatusCode.Should().Be(HttpStatusCode.Created);

        // Act
        using var duplicate = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DbContext.Quizzes.CountAsync()).Should().Be(1);
        Notifications.Notifications.Should().ContainSingle();
    }

    [Fact]
    public async Task ReturnsConflictForConcurrentRequestsWithTheSameTitle()
    {
        // Arrange
        var request = ValidRequest();

        // Act
        var responses = await Task.WhenAll(
            Client.PostAsJsonAsync("/quizzes", request),
            Client.PostAsJsonAsync("/quizzes", request));
        using var first = responses[0];
        using var second = responses[1];

        // Assert
        new[] { first.StatusCode, second.StatusCode }
            .Should().BeEquivalentTo(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        (await DbContext.Quizzes.CountAsync()).Should().Be(1);
        (await DbContext.QuizCategories.CountAsync()).Should().Be(1);
        Notifications.Notifications.Should().ContainSingle();
    }

    [Fact]
    public async Task ReturnsValidationProblemForInvalidTitleDescriptionAndCategoryId()
    {
        // Arrange
        var request = ValidRequest() with
        {
            Title = "ab",
            Description = new string('a', 501),
            CategoryIds = [Guid.Empty]
        };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        await AssertValidationProblemAsync(response, "Title", "Description", "CategoryIds[0]");
        await AssertNoQuizWasCreatedAsync();
    }

    [Fact]
    public async Task ReturnsValidationProblemForEmptyCategoriesAndInvalidTimeLimit()
    {
        // Arrange
        var request = ValidRequest() with { CategoryIds = [], Settings = new QuizSettingsDto(0, null, null) };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        await AssertValidationProblemAsync(response, "CategoryIds", "Settings.TimeLimitSeconds");
        await AssertNoQuizWasCreatedAsync();
    }

    [Fact]
    public async Task DeletesQuizAndCascadesToImageAndCategoryLinkRecords()
    {
        // Arrange
        var quiz = QuizzesTestData.Create(
            "History Quiz", "Questions about history", QuizSettings.Empty(), history.Id, geography.Id);
        var otherQuiz = QuizzesTestData.Create(
            "Mixed Quiz", "Questions about history and geography", QuizSettings.Empty(), history.Id);
        var image = QuizImage.New(QuizImageId.New(), "cover.png", quiz.Id);
        var otherImage = QuizImage.New(QuizImageId.New(), "other.png", otherQuiz.Id);
        DbContext.Quizzes.AddRange(quiz, otherQuiz);
        DbContext.QuizImages.AddRange(image, otherImage);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.DeleteAsync($"/quizzes/{quiz.Id.Value}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DbContext.Quizzes.AnyAsync(item => item.Id == quiz.Id)).Should().BeFalse();
        (await DbContext.QuizImages.AnyAsync(item => item.QuizId == quiz.Id)).Should().BeFalse();
        (await DbContext.QuizCategories.AnyAsync(link => link.QuizId == quiz.Id)).Should().BeFalse();

        (await DbContext.Categories.CountAsync()).Should().Be(2);
        (await DbContext.Quizzes.AnyAsync(item => item.Id == otherQuiz.Id)).Should().BeTrue();
        (await DbContext.QuizImages.AnyAsync(item => item.Id == otherImage.Id)).Should().BeTrue();
        (await DbContext.QuizCategories.AnyAsync(link =>
            link.QuizId == otherQuiz.Id && link.CategoryId == history.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task DeleteReturnsNotFoundForUnknownQuiz()
    {
        // Arrange
        var missingId = Guid.NewGuid();

        // Act
        using var response = await Client.DeleteAsync($"/quizzes/{missingId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Detail.Should().Contain(missingId.ToString());
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", "Id")]
    [InlineData("not-a-guid", "id")]
    public async Task DeleteReturnsBadRequestForInvalidQuizId(string id, string fieldName)
    {
        // Arrange
        var path = $"/quizzes/{id}";

        // Act
        using var response = await Client.DeleteAsync(path);

        // Assert
        await AssertValidationProblemAsync(response, fieldName);
    }

    private CreateQuizDto ValidRequest() => new(
        "History Quiz", "Questions about history", [history.Id.Value], new QuizSettingsDto(30, false, true));

    private async Task AssertNoQuizWasCreatedAsync()
    {
        (await DbContext.Quizzes.AnyAsync()).Should().BeFalse();
        (await DbContext.QuizCategories.AnyAsync()).Should().BeFalse();
        Notifications.Notifications.Should().BeEmpty();
    }

    private static async Task AssertValidationProblemAsync(HttpResponseMessage response, params string[] fields)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Status.Should().Be((int)HttpStatusCode.BadRequest);
        problem.Errors.Keys.Should().Contain(fields);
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
