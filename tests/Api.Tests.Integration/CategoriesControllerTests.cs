using System.Net;
using System.Net.Http.Json;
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
        var quiz = QuizzesTestData.Create(
            "History Quiz", "Questions about history", QuizSettings.Empty(), existingCategory.Id);
        DbContext.Quizzes.Add(quiz);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.GetAsync($"/categories/{existingCategory.Id.Value}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var category = await response.Content.ReadFromJsonAsync<CategoryDetailsDto>();
        category.Should().NotBeNull();
        category!.Id.Should().Be(existingCategory.Id.Value);
        category.Name.Should().Be(existingCategory.Name);
        category.Quizzes.Should().Equal(new CategoryQuizDto(quiz.Id.Value, quiz.Title));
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

        var id = new CategoryId(created.Id);
        var stored = await DbContext.Categories.AsNoTracking().SingleAsync(category => category.Id == id);
        stored.Name.Should().Be(name);
    }

    [Fact]
    public async Task ReturnsConflictForExistingName()
    {
        // Arrange
        var request = new CreateCategoryDto(existingCategory.Name);

        // Act
        using var response = await Client.PostAsJsonAsync("/categories", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        (await DbContext.Categories.CountAsync(category => category.Name == existingCategory.Name))
            .Should().Be(1);
    }

    [Fact]
    public async Task ReturnsValidationProblemForInvalidName()
    {
        // Arrange
        var request = new CreateCategoryDto("   ");

        // Act
        using var response = await Client.PostAsJsonAsync("/categories", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem.Errors.Should().ContainKey(nameof(CreateCategoryDto.Name));
        (await DbContext.Categories.CountAsync(c => c.Name == existingCategory.Name)).Should().Be(1);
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
