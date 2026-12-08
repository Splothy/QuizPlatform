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
        using var response = await Client.GetAsync("/quizzes");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<QuizListItemDto[]>()).Should().BeEmpty();
    }

    [Fact]
    public async Task ListsQuizzesWithTheirAssignedCategories()
    {
        var settings = QuizSettings.New(45, true, false);
        var mixed = QuizzesTestData.Create(
            "Mixed Quiz", "Questions about history and geography", settings, history.Id, geography.Id);
        var geographyOnly = QuizzesTestData.Create(
            "Geography Quiz", "Questions about geography", QuizSettings.Empty(), geography.Id);
        DbContext.Quizzes.AddRange(mixed, geographyOnly);
        await DbContext.SaveChangesAsync();

        using var response = await Client.GetAsync("/quizzes");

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
    public async Task CreatesQuizWithCategoryLinksAndJsonSettingsBeforeNotifying()
    {
        var settings = new QuizSettingsDto(30, false, true);
        var request = ValidRequest() with
        {
            CategoryIds = [history.Id.Value, geography.Id.Value, history.Id.Value],
            Settings = settings
        };
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<QuizDto>();
        created.Should().NotBeNull();
        created!.Id.Should().NotBeEmpty();
        created.Title.Should().Be(request.Title);
        created.Description.Should().Be(request.Description);
        created.Settings.Should().Be(settings);
        created.CategoryIds.Should().BeEquivalentTo(new[] { history.Id.Value, geography.Id.Value });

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

    [Fact]
    public async Task UsesEmptySettingsWhenSettingsAreOmitted()
    {
        var request = new
        {
            Title = "History Quiz",
            Description = "Questions about history",
            CategoryIds = new[] { history.Id.Value }
        };
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var quiz = await DbContext.Quizzes.AsNoTracking().SingleAsync();
        QuizSettingsDto.FromDomainModel(quiz.Settings).Should().Be(new QuizSettingsDto(null, null, null));
    }

    [Fact]
    public async Task ReturnsEveryMissingCategoryIdWithoutCreatingQuiz()
    {
        var firstMissing = Guid.NewGuid();
        var secondMissing = Guid.NewGuid();
        var request = ValidRequest() with { CategoryIds = [firstMissing, history.Id.Value, secondMissing] };
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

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
        var request = ValidRequest();
        using var first = await Client.PostAsJsonAsync("/quizzes", request);
        first.StatusCode.Should().Be(HttpStatusCode.Created);

        using var duplicate = await Client.PostAsJsonAsync("/quizzes", request);

        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DbContext.Quizzes.CountAsync()).Should().Be(1);
        Notifications.Notifications.Should().ContainSingle();
    }

    [Fact]
    public async Task ReturnsConflictForConcurrentRequestsWithTheSameTitle()
    {
        var request = ValidRequest();
        var responses = await Task.WhenAll(
            Client.PostAsJsonAsync("/quizzes", request),
            Client.PostAsJsonAsync("/quizzes", request));
        using var first = responses[0];
        using var second = responses[1];

        new[] { first.StatusCode, second.StatusCode }
            .Should().BeEquivalentTo(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        (await DbContext.Quizzes.CountAsync()).Should().Be(1);
        (await DbContext.QuizCategories.CountAsync()).Should().Be(1);
        Notifications.Notifications.Should().ContainSingle();
    }

    [Fact]
    public async Task ReturnsValidationProblemForInvalidTitleDescriptionAndCategoryId()
    {
        var request = new CreateQuizDto("ab", new string('a', 501), [Guid.Empty]);
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        await AssertValidationProblemAsync(response, "Title", "Description", "CategoryIds[0]");
        await AssertNoQuizWasCreatedAsync();
    }

    [Fact]
    public async Task ReturnsValidationProblemForEmptyCategoriesAndInvalidTimeLimit()
    {
        var request = ValidRequest() with { CategoryIds = [], Settings = new QuizSettingsDto(0, null, null) };
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        await AssertValidationProblemAsync(response, "CategoryIds", "Settings.TimeLimitSeconds");
        await AssertNoQuizWasCreatedAsync();
    }

    private CreateQuizDto ValidRequest() => new("History Quiz", "Questions about history", [history.Id.Value]);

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
