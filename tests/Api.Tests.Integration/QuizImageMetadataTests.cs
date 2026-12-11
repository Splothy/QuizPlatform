using System.Net;
using System.Net.Http.Json;
using Api.Dtos.Quizzes;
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

public sealed class QuizImageMetadataTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private readonly Category category = CategoriesTestData.Create("History");
    private Quiz quiz = null!;
    private Quiz otherQuiz = null!;
    private bool dataSeeded;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        quiz = QuizzesTestData.Create("History Quiz", "Questions about history", QuizSettings.Empty(), category.Id);
        otherQuiz = QuizzesTestData.Create("Other Quiz", "Other history questions", QuizSettings.Empty(), category.Id);
        DbContext.Categories.Add(category);
        DbContext.Quizzes.AddRange(quiz, otherQuiz);
        await DbContext.SaveChangesAsync();
        dataSeeded = true;
    }

    [Fact]
    public async Task ListsOnlyImagesAssignedToTheRequestedQuiz()
    {
        // Arrange
        var second = QuizImagesTestData.Create(quiz.Id, "timeline.png");
        var first = QuizImagesTestData.Create(quiz.Id, "cover.png");
        var other = QuizImagesTestData.Create(otherQuiz.Id, "other.png");
        DbContext.QuizImages.AddRange(second, first, other);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.GetAsync($"/quizzes/{quiz.Id.Value}/images");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var images = await response.Content.ReadFromJsonAsync<QuizImageDto[]>();
        images.Should().NotBeNull();
        images!.Should().Equal(
            new QuizImageDto(first.Id.Value, quiz.Id.Value, first.OriginalName),
            new QuizImageDto(second.Id.Value, quiz.Id.Value, second.OriginalName));
    }

    [Fact]
    public async Task ListsAnEmptyArrayForQuizWithoutImages()
    {
        // Arrange
        var path = $"/quizzes/{quiz.Id.Value}/images";

        // Act
        using var response = await Client.GetAsync(path);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<QuizImageDto[]>()).Should().BeEmpty();
    }

    [Fact]
    public async Task ListReturnsNotFoundForUnknownQuiz()
    {
        // Arrange
        var missingQuizId = Guid.NewGuid();

        // Act
        using var response = await Client.GetAsync($"/quizzes/{missingQuizId}/images");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Title.Should().Be("Quiz not found");
    }

    [Fact]
    public async Task GetsMetadataForAnImageThatBelongsToTheQuiz()
    {
        // Arrange
        var image = QuizImagesTestData.Create(quiz.Id, "cover.png");
        DbContext.QuizImages.Add(image);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.GetAsync($"/quizzes/{quiz.Id.Value}/images/{image.Id.Value}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<QuizImageDto>())
            .Should().Be(new QuizImageDto(image.Id.Value, quiz.Id.Value, image.OriginalName));
    }

    [Fact]
    public async Task ReturnsNotFoundWhenImageBelongsToAnotherQuiz()
    {
        // Arrange
        var image = QuizImagesTestData.Create(otherQuiz.Id, "other.png");
        DbContext.QuizImages.Add(image);
        await DbContext.SaveChangesAsync();

        // Act
        using var response = await Client.GetAsync($"/quizzes/{quiz.Id.Value}/images/{image.Id.Value}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Title.Should().Be("Quiz image not found");
    }

    [Fact]
    public async Task ReturnsNotFoundForUnknownImage()
    {
        // Arrange
        var missingImageId = Guid.NewGuid();

        // Act
        using var response = await Client.GetAsync($"/quizzes/{quiz.Id.Value}/images/{missingImageId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/quizzes/00000000-0000-0000-0000-000000000000/images", "quizId")]
    [InlineData("/quizzes/not-a-guid/images", "quizId")]
    [InlineData("/quizzes/00000000-0000-0000-0000-000000000000/images/11111111-1111-1111-1111-111111111111", "quizId")]
    [InlineData("/quizzes/11111111-1111-1111-1111-111111111111/images/00000000-0000-0000-0000-000000000000", "imageId")]
    [InlineData("/quizzes/11111111-1111-1111-1111-111111111111/images/not-a-guid", "imageId")]
    public async Task ReturnsValidationProblemForInvalidRouteId(string path, string fieldName)
    {
        // Arrange
        // InlineData provides invalid IDs for the list and detail routes.

        // Act
        using var response = await Client.GetAsync(path);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Errors.Should().ContainKey(fieldName);
    }

    public override async Task DisposeAsync()
    {
        try
        {
            if (dataSeeded)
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
