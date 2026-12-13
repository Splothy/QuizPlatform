using System.Net;
using System.Net.Http.Json;
using System.Text;
using Api.Dtos.Categories;
using Domain.Categories;
using Domain.Quizzes;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tests.Common;
using Tests.Data.Categories;
using Tests.Data.Quizzes;
using Xunit;

namespace Api.Tests.Integration;

public sealed class CategoriesControllerTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private readonly Category existingCategory = CategoriesTestData.Create("History");
    private bool databaseInitialized;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        databaseInitialized = true;
        DbContext.Categories.Add(existingCategory);
        await DbContext.SaveChangesAsync();
    }

    [Fact]
    public async Task GetsExistingCategoryById()
    {
        // Arrange
        // InitializeAsync seeds existingCategory.

        // Act
        using var response = await Client.GetAsync($"/categories/{existingCategory.Id.Value}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var category = await response.Content.ReadFromJsonAsync<CategoryDetailsDto>();
        category.Should().NotBeNull();
        category!.Id.Should().Be(existingCategory.Id.Value);
        category.Name.Should().Be(existingCategory.Name);
        category.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
        category.CreatedAt.Should().BeCloseTo(existingCategory.CreatedAt, TimeSpan.FromMicroseconds(1));
        category.Quizzes.Should().BeEmpty();
    }

    [Fact]
    public async Task GetsOnlyQuizzesAssignedToTheRequestedCategory()
    {
        // Arrange
        var geography = CategoriesTestData.Create("Geography");
        var historyQuiz = QuizzesTestData.Create(
            "History Quiz", "Questions about history", QuizSettings.Empty(), existingCategory.Id);
        var mixedQuiz = QuizzesTestData.Create(
            "Mixed Quiz", "Questions about both topics", QuizSettings.Empty(), existingCategory.Id, geography.Id);
        var geographyQuiz = QuizzesTestData.Create(
            "Geography Quiz", "Questions about geography", QuizSettings.Empty(), geography.Id);
        DbContext.Categories.Add(geography);
        DbContext.Quizzes.AddRange(historyQuiz, mixedQuiz, geographyQuiz);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.GetAsync($"/categories/{existingCategory.Id.Value}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var category = await response.Content.ReadFromJsonAsync<CategoryDetailsDto>();
        category.Should().NotBeNull();
        category!.Quizzes.Should().Equal(
            new CategoryQuizDto(historyQuiz.Id.Value, historyQuiz.Title),
            new CategoryQuizDto(mixedQuiz.Id.Value, mixedQuiz.Title));
    }

    [Fact]
    public async Task ReturnsNotFoundForUnknownCategoryId()
    {
        // Arrange
        var id = Guid.NewGuid();

        // Act
        using var response = await Client.GetAsync($"/categories/{id}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Status.Should().Be((int)HttpStatusCode.NotFound);
        problem.Detail.Should().Contain(id.ToString());
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("not-a-guid")]
    public async Task ReturnsValidationProblemForInvalidCategoryId(string id)
    {
        // Arrange
        // The invalid route value comes from InlineData.

        // Act
        using var response = await Client.GetAsync($"/categories/{id}");

        // Assert
        await AssertValidationProblemAsync(response, "id");
    }

    [Fact]
    public async Task CreatesCategoryAndPersistsIt()
    {
        // Arrange
        const string name = "Science";

        // Act
        using var response = await Client.PostAsJsonAsync("/categories", new CreateCategoryDto(name));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<CategoryDto>();
        created.Should().NotBeNull();
        created!.Id.Should().NotBeEmpty();
        created.Name.Should().Be(name);
        created.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
        (response.Headers.Location?.AbsolutePath).Should().Be($"/categories/{created.Id}");

        var id = new CategoryId(created.Id);
        var stored = await DbContext.Categories.AsNoTracking().SingleAsync(category => category.Id == id);
        stored.Name.Should().Be(name);
        stored.CreatedAt.Should().BeCloseTo(created.CreatedAt, TimeSpan.FromMicroseconds(1));
    }

    [Fact]
    public async Task ReturnsConflictForExistingName()
    {
        // Arrange
        // InitializeAsync seeds the category whose name is reused below.

        // Act
        using var response = await Client.PostAsJsonAsync(
            "/categories", new CreateCategoryDto(existingCategory.Name));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem!.Status.Should().Be((int)HttpStatusCode.Conflict);
        (await DbContext.Categories.CountAsync(category => category.Name == existingCategory.Name))
            .Should().Be(1);
    }

    [Fact]
    public async Task CreatesOnlyOneCategoryWhenRequestsUseTheSameNameConcurrently()
    {
        // Arrange
        const string name = "Geography";
        var request = new CreateCategoryDto(name);

        // Act
        var first = Client.PostAsJsonAsync("/categories", request);
        var second = Client.PostAsJsonAsync("/categories", request);

        await Task.WhenAll(first, second);
        using var firstResponse = await first;
        using var secondResponse = await second;

        // Assert
        new[] { firstResponse.StatusCode, secondResponse.StatusCode }
            .Should().BeEquivalentTo(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        (await DbContext.Categories.CountAsync(category => category.Name == name)).Should().Be(1);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"name":"   "}""")]
    public async Task ReturnsValidationProblemForMissingOrBlankName(string json)
    {
        // Arrange
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        // Act
        using var response = await Client.PostAsync("/categories", content);

        // Assert
        await AssertValidationProblemAsync(response, nameof(CreateCategoryDto.Name));
        (await DbContext.Categories.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ReturnsValidationProblemWhenCommandNameExceedsMaximumLength()
    {
        // Arrange
        var request = new CreateCategoryDto(new string('a', 256));

        // Act
        using var response = await Client.PostAsJsonAsync("/categories", request);

        // Assert
        await AssertValidationProblemAsync(response, nameof(CreateCategoryDto.Name));
        (await DbContext.Categories.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ListsCategoriesOrderedByNameWithTheirQuizzes()
    {
        // Arrange
        var geography = CategoriesTestData.Create("Geography");
        var science = CategoriesTestData.Create("Science");
        var quiz = QuizzesTestData.Create(
            "Mixed Quiz", "Questions about both topics", QuizSettings.Empty(), geography.Id, existingCategory.Id);
        DbContext.Categories.AddRange(geography, science);
        DbContext.Quizzes.Add(quiz);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.GetAsync("/categories");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var categories = await response.Content.ReadFromJsonAsync<CategoryDetailsDto[]>();
        categories.Should().NotBeNull();
        categories!.Select(category => (category.Id, category.Name))
            .Should().Equal(
                (geography.Id.Value, geography.Name),
                (existingCategory.Id.Value, existingCategory.Name),
                (science.Id.Value, science.Name));
        categories[0].Quizzes.Should().Equal(new CategoryQuizDto(quiz.Id.Value, quiz.Title));
        categories[1].Quizzes.Should().Equal(new CategoryQuizDto(quiz.Id.Value, quiz.Title));
        categories[2].Quizzes.Should().BeEmpty();
    }

    [Fact]
    public async Task ListsNoCategoriesWhenTheDatabaseIsEmpty()
    {
        // Arrange
        await DbContext.Categories.ExecuteDeleteAsync();

        // Act
        using var response = await Client.GetAsync("/categories");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<CategoryDetailsDto[]>()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Science")]
    [InlineData("History")]
    public async Task UpdatesCategoryOrKeepsItsOwnName(string name)
    {
        // Arrange
        var request = new UpdateCategoryDto(name);

        // Act
        using var response = await Client.PutAsJsonAsync($"/categories/{existingCategory.Id.Value}", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await response.Content.ReadFromJsonAsync<CategoryDto>();
        updated.Should().NotBeNull();
        updated!.Id.Should().Be(existingCategory.Id.Value);
        updated.Name.Should().Be(name);
        var stored = await DbContext.Categories.AsNoTracking().SingleAsync(item => item.Id == existingCategory.Id);
        stored.Name.Should().Be(name);
        stored.CreatedAt.Should().BeCloseTo(existingCategory.CreatedAt, TimeSpan.FromMicroseconds(1));
    }

    [Fact]
    public async Task UpdateReturnsConflictWhenAnotherCategoryHasTheName()
    {
        // Arrange
        var other = CategoriesTestData.Create("Science");
        DbContext.Categories.Add(other);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.PutAsJsonAsync(
            $"/categories/{existingCategory.Id.Value}", new UpdateCategoryDto(other.Name));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var stored = await DbContext.Categories.AsNoTracking().SingleAsync(item => item.Id == existingCategory.Id);
        stored.Name.Should().Be(existingCategory.Name);
    }

    [Fact]
    public async Task UpdateReturnsNotFoundForUnknownCategory()
    {
        // Arrange
        var id = Guid.NewGuid();

        // Act
        using var response = await Client.PutAsJsonAsync($"/categories/{id}", new UpdateCategoryDto("Science"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await DbContext.Categories.CountAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(256)]
    public async Task UpdateReturnsBadRequestForInvalidName(int length)
    {
        // Arrange
        var request = new UpdateCategoryDto(new string('a', length));

        // Act
        using var response = await Client.PutAsJsonAsync($"/categories/{existingCategory.Id.Value}", request);

        // Assert
        await AssertValidationProblemAsync(response, nameof(UpdateCategoryDto.Name));
    }

    [Fact]
    public async Task UpdateReturnsBadRequestForEmptyCategoryId()
    {
        // Arrange
        var request = new UpdateCategoryDto("Science");

        // Act
        using var response = await Client.PutAsJsonAsync($"/categories/{Guid.Empty}", request);

        // Assert
        await AssertValidationProblemAsync(response, "Id");
    }

    [Fact]
    public async Task DeletesAnUnusedCategory()
    {
        // Arrange
        var path = $"/categories/{existingCategory.Id.Value}";

        // Act
        using var response = await Client.DeleteAsync(path);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DbContext.Categories.AnyAsync(item => item.Id == existingCategory.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteReturnsConflictWhenCategoryIsAssignedToAQuiz()
    {
        // Arrange
        var quiz = QuizzesTestData.Create(
            "History Quiz", "Questions about history", QuizSettings.Empty(), existingCategory.Id);
        DbContext.Quizzes.Add(quiz);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.DeleteAsync($"/categories/{existingCategory.Id.Value}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Title.Should().Be("Category is in use");
        (await DbContext.Categories.AnyAsync(item => item.Id == existingCategory.Id)).Should().BeTrue();
        (await DbContext.QuizCategories.AnyAsync(link =>
            link.QuizId == quiz.Id && link.CategoryId == existingCategory.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task DeleteReturnsNotFoundForUnknownCategory()
    {
        // Arrange
        var id = Guid.NewGuid();

        // Act
        using var response = await Client.DeleteAsync($"/categories/{id}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", "Id")]
    [InlineData("not-a-guid", "id")]
    public async Task DeleteReturnsBadRequestForInvalidCategoryId(string id, string propertyName)
    {
        // Arrange
        var path = $"/categories/{id}";

        // Act
        using var response = await Client.DeleteAsync(path);

        // Assert
        await AssertValidationProblemAsync(response, propertyName);
        (await DbContext.Categories.AnyAsync(item => item.Id == existingCategory.Id)).Should().BeTrue();
    }

    private static async Task AssertValidationProblemAsync(HttpResponseMessage response, string propertyName)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Status.Should().Be((int)HttpStatusCode.BadRequest);
        problem.Errors.Should().ContainKey(propertyName);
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
