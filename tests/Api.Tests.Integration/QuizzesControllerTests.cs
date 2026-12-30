using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Dtos.Quizzes;
using Application.Quizzes.Commands;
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
        listed.QuestionCount.Should().Be(0);
        listed.Categories.Select(category => category.Id)
            .Should().BeEquivalentTo(new[] { history.Id.Value, geography.Id.Value });
    }

    [Fact]
    public async Task CreateQuizWithoutQuestionsKeepsLegacyContract()
    {
        // Arrange
        var quiz = ValidCreateRequest();
        var request = new { quiz.Title, quiz.Description, quiz.CategoryIds, quiz.Settings };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var details = await Client.GetFromJsonAsync<QuizDetailsDto>(response.Headers.Location);
        details!.Questions.Should().BeEmpty();
        details.Settings.Should().Be(quiz.Settings);
    }

    [Fact]
    public async Task QuizQuestionsKeepOrderAndIdsUntilQuizIsDeleted()
    {
        // Arrange
        var request = ValidCreateRequest() with
        {
            Questions =
            [
                new(" Second letter? ", ValidAnswers()),
                new("Letter after A?", ValidAnswers().Reverse().ToArray())
            ]
        };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<QuizDto>();
        var path = $"/quizzes/{created!.Id}";
        response.Headers.Location!.AbsolutePath.Should().Be(path);
        Notifications.Notifications.Should().ContainSingle(item => item.Id.Value == created.Id && item.WasPersisted);

        var list = await Client.GetFromJsonAsync<JsonElement[]>("/quizzes");
        var listed = list!.Single();
        listed.GetProperty("questionCount").GetInt32().Should().Be(2);
        listed.TryGetProperty("questions", out _).Should().BeFalse();

        var details = await Client.GetFromJsonAsync<QuizDetailsDto>(path);
        details!.Questions.Select(item => item.Text).Should().Equal("Second letter?", "Letter after A?");
        details.Questions.Select(item => item.Id).Should().OnlyHaveUniqueItems().And.NotContain(Guid.Empty);
        details.Questions.SelectMany(item => item.Answers).Select(item => item.Id)
            .Should().OnlyHaveUniqueItems().And.NotContain(Guid.Empty);
        details.Questions[0].Answers.Select(answer => answer.Text).Should().Equal("A", "B", "C", "D");
        details.Questions[1].Answers.Select(answer => answer.Text).Should().Equal("D", "C", "B", "A");
        details.Questions[0].Answers.Single(answer => answer.IsCorrect).Text.Should().Be("B");

        var update = CreateUpdateRequest(created.Id, geography.Id.Value);
        using var updated = await Client.PutAsJsonAsync("/quizzes", update);
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        var reloaded = await Client.GetFromJsonAsync<QuizDetailsDto>(path);
        reloaded!.Title.Should().Be(update.Title);
        reloaded.Questions.Should().BeEquivalentTo(details.Questions, options => options.WithStrictOrdering());

        using var deleted = await Client.DeleteAsync(path);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await DbContext.Questions.AnyAsync()).Should().BeTrue();
        (await DbContext.Answers.AnyAsync()).Should().BeTrue();
    }

    public static TheoryData<CreateQuestionInput[], string> InvalidQuestions()
    {
        var answers = ValidAnswers();
        var question = new CreateQuestionInput("Second letter?", answers);
        const string field = "Questions[1].Answers";
        return new TheoryData<CreateQuestionInput[], string>
        {
            { [], "Questions" },
            { [question, null!], "Questions[1]" },
            { [question, question with { Text = "  " }], "Questions[1].Text" },
            { [question, question with { Answers = null! }], field },
            { [question, question with { Answers = answers[..3] }], field },
            { [question, question with { Answers = [.. answers, new("E", false)] }], field },
            { [question, question with { Answers = [answers[0], new("B", false), .. answers[2..]] }], field },
            { [question, question with { Answers = [new("A", true), .. answers[1..]] }], field },
            { [question, question with { Answers = [null!, .. answers[1..]] }], field + "[0]" },
            { [question, question with { Answers = [new(" ", false), .. answers[1..]] }], field + "[0].Text" }
        };
    }

    [Theory]
    [MemberData(nameof(InvalidQuestions))]
    public async Task InvalidQuestionsReturnFieldErrorWithoutSavingQuiz(CreateQuestionInput[] questions, string field)
    {
        // Arrange
        var request = ValidCreateRequest() with { Questions = questions };

        // Act
        using var response = await Client.PostAsJsonAsync("/quizzes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey(field);
        (await DbContext.Quizzes.AnyAsync()).Should().BeFalse();
        (await DbContext.Questions.AnyAsync()).Should().BeFalse();
        (await DbContext.Answers.AnyAsync()).Should().BeFalse();
        Notifications.Notifications.Should().BeEmpty();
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
    public async Task TrashKeepsImageRowsAndCategoryLinksForRestoration()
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
        (await DbContext.Quizzes.AnyAsync(item => item.Id == quiz.Id && item.DeletedAt != null)).Should().BeTrue();
        (await DbContext.QuizCategories.AnyAsync(link => link.QuizId == quiz.Id)).Should().BeTrue();
        (await DbContext.QuizImages.AnyAsync(item => item.QuizId == quiz.Id)).Should().BeTrue();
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

    private static CreateAnswerInput[] ValidAnswers() =>
        [new(" A ", false), new("B", true), new("C", false), new("D", false)];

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
