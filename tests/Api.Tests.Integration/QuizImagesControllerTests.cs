using System.Net;
using System.Net.Http.Json;
using Api.Dtos.Quizzes;
using Domain.Categories;
using Domain.Quizzes;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Tests.Data.Categories;
using Tests.Data.Quizzes;
using Xunit;

namespace Api.Tests.Integration;

public sealed class QuizImagesControllerTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private readonly Category category = CategoriesTestData.Create("History");
    private Quiz quiz = null!;
    private bool databaseInitialized;

    private TestFileStorage Storage => Factory.Services.GetRequiredService<TestFileStorage>();

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        databaseInitialized = true;
        Storage.Reset();

        quiz = QuizzesTestData.Create(
            "History Quiz", "Questions about history", QuizSettings.Empty(), category.Id);
        DbContext.Categories.Add(category);
        DbContext.Quizzes.Add(quiz);
        await DbContext.SaveChangesAsync();
    }

    [Fact]
    public async Task UploadImageSavesFileAndRecord()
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

        var imageId = new QuizImageId(created!.Id);
        var stored = await DbContext.QuizImages.AsNoTracking()
            .SingleAsync(image => image.Id == imageId);
        stored.QuizId.Should().Be(quiz.Id);
        stored.OriginalName.Should().Be(fileName);

        var expectedPath = $"{quiz.Id.Value}/{imageId.Value}.png";
        Storage.SavedFiles.Should().ContainKey(expectedPath);
        Storage.SavedFiles[expectedPath].Should().Equal(bytes);
    }

    [Fact]
    public async Task UploadImageReturns404ForMissingQuiz()
    {
        // Arrange
        var missingQuizId = Guid.NewGuid();
        using var form = CreateMultipartContent([10, 20, 30, 40], "cover.png");

        // Act
        using var response = await Client.PostAsync($"/quizzes/{missingQuizId}/images", form);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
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
            if (databaseInitialized)
            {
                await DbContext.Quizzes.ExecuteDeleteAsync();
                await DbContext.Categories.Where(item => item.Id == category.Id).ExecuteDeleteAsync();
            }
        }
        finally
        {
            await base.DisposeAsync();
        }
    }
}
