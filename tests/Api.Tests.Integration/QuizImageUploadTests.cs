using Domain.Categories;
using Domain.Quizzes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Tests.Data.Categories;
using Tests.Data.Quizzes;
using System.Net;
using System.Net.Http.Json;
using Api.Dtos.Quizzes;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using FluentAssertions;

namespace Api.Tests.Integration;

public sealed class QuizImageUploadTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private readonly Category category = CategoriesTestData.Create("History");
    private Quiz quiz = null!;
    private bool dataSeeded;

    private TestFileStorage Storage => Factory.Services.GetRequiredService<TestFileStorage>();

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        Storage.Reset();

        quiz = QuizzesTestData.Create(
            "History Quiz", "Questions about history", QuizSettings.Empty(), category.Id);
        DbContext.Categories.Add(category);
        DbContext.Quizzes.Add(quiz);
        await DbContext.SaveChangesAsync();
        dataSeeded = true;
    }

    private static MultipartFormDataContent CreateMultipartContent(byte[] bytes, string fileName)
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", fileName);
        return form;
    }

    public override async Task DisposeAsync()
    {
        try
        {
            if (dataSeeded)
            {
                await DbContext.Quizzes.Where(item => item.Id == quiz.Id).ExecuteDeleteAsync();
                await DbContext.Categories.Where(item => item.Id == category.Id).ExecuteDeleteAsync();
            }
        }
        finally
        {
            await base.DisposeAsync();
        }
    }

    [Fact]
    public async Task UploadsQuizImageAndReturnsCreated()
    {
        // Arrange
        byte[] bytes = [10, 20, 30, 40];
        const string fileName = "cover.png";
        using var form = CreateMultipartContent(bytes, fileName);

        // Act
        using var response = await Client.PostAsync($"/quizzes/{quiz.Id.Value}/images", form);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await response.Content.ReadFromJsonAsync<QuizImageDto>();
        created.Should().NotBeNull();
        created!.Id.Should().NotBeEmpty();
        created.QuizId.Should().Be(quiz.Id.Value);
        created.OriginalName.Should().Be(fileName);

        var imageId = new QuizImageId(created.Id);
        var stored = await DbContext.QuizImages.AsNoTracking()
            .SingleAsync(image => image.Id == imageId);

        stored.QuizId.Should().Be(quiz.Id);
        stored.OriginalName.Should().Be(fileName);

        var expectedPath = $"{quiz.Id.Value}/{created.Id}.png";
        Storage.SavedFiles.Should().ContainKey(expectedPath);
        Storage.SavedFiles[expectedPath].Should().Equal(bytes);
    }

    [Fact]
    public async Task ReturnsBadRequestForEmptyImage()
    {
        // Arrange
        using var form = CreateMultipartContent([], "cover.png");

        // Act
        using var response = await Client.PostAsync($"/quizzes/{quiz.Id.Value}/images", form);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Errors.Should().ContainKey("Length");
        (await DbContext.QuizImages.AnyAsync()).Should().BeFalse();
        Storage.SaveAttempts.Should().Be(0);
    }

    [Fact]
    public async Task ReturnsNotFoundForUnknownQuiz()
    {
        // Arrange
        var missingQuizId = Guid.NewGuid();
        using var form = CreateMultipartContent([10, 20, 30, 40], "cover.png");

        // Act
        using var response = await Client.PostAsync($"/quizzes/{missingQuizId}/images", form);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Detail.Should().Contain(missingQuizId.ToString());
        (await DbContext.QuizImages.AnyAsync()).Should().BeFalse();
        Storage.SaveAttempts.Should().Be(0);
    }

    [Fact]
    public async Task RollsBackImageRecordWhenStorageFails()
    {
        // Arrange
        Storage.FailOnSave = true;
        using var form = CreateMultipartContent([10, 20, 30, 40], "cover.png");

        // Act
        using var response = await Client.PostAsync($"/quizzes/{quiz.Id.Value}/images", form);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        Storage.SaveAttempts.Should().Be(1);
        Storage.SavedFiles.Should().BeEmpty();
        (await DbContext.QuizImages.AnyAsync(image => image.QuizId == quiz.Id)).Should().BeFalse();
        (await DbContext.Quizzes.AnyAsync(item => item.Id == quiz.Id)).Should().BeTrue();
    }
}
