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
                await DbContext.Quizzes.ExecuteDeleteAsync();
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

    [Theory]
    [InlineData("cover.png")]
    [InlineData("replacement.jpg")]
    public async Task ReplacesImageBytesAndMetadataWithoutChangingItsId(string replacementName)
    {
        // Arrange
        var image = await SeedImageAsync();
        var originalPath = ImagePath(image.Id, image.OriginalName);
        byte[] replacementBytes = [50, 60, 70];
        var replacementPath = ImagePath(image.Id, replacementName);
        using var form = CreateMultipartContent(replacementBytes, replacementName);

        // Act
        using var response = await Client.PutAsync(ImageUrl(image.Id), form);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<QuizImageDto>())
            .Should().Be(new QuizImageDto(image.Id.Value, quiz.Id.Value, replacementName));
        var stored = await DbContext.QuizImages.AsNoTracking().SingleAsync();
        stored.Id.Should().Be(image.Id);
        stored.OriginalName.Should().Be(replacementName);
        Storage.SavedFiles.Keys.Should().ContainSingle().Which.Should().Be(replacementPath);
        Storage.SavedFiles[replacementPath].Should().Equal(replacementBytes);
        if (originalPath != replacementPath)
        {
            Storage.SavedFiles.Should().NotContainKey(originalPath);
        }
    }

    [Fact]
    public async Task DeletesImageRecordAndFileWithoutDeletingQuiz()
    {
        // Arrange
        var image = await SeedImageAsync();

        // Act
        using var response = await Client.DeleteAsync(ImageUrl(image.Id));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DbContext.QuizImages.AnyAsync(item => item.Id == image.Id)).Should().BeFalse();
        (await DbContext.Quizzes.AnyAsync(item => item.Id == quiz.Id)).Should().BeTrue();
        Storage.SavedFiles.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImageMutationReturnsNotFoundForImageOfAnotherQuiz(bool replace)
    {
        // Arrange
        var image = await SeedImageAsync();
        var other = QuizzesTestData.Create("Other Quiz", "Other questions", QuizSettings.Empty(), category.Id);
        DbContext.Quizzes.Add(other);
        await DbContext.SaveChangesAsync();
        var path = $"/quizzes/{other.Id.Value}/images/{image.Id.Value}";
        using var request = CreateImageMutationRequest(replace, path);

        // Act
        using var response = await Client.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await AssertOriginalImageAsync(image);
        Storage.SaveAttempts.Should().Be(1);
        Storage.DeleteAttempts.Should().Be(0);
    }

    [Fact]
    public async Task ReplaceReturnsBadRequestForEmptyFile()
    {
        // Arrange
        var image = await SeedImageAsync();
        using var form = CreateMultipartContent([], "replacement.png");

        // Act
        using var response = await Client.PutAsync(ImageUrl(image.Id), form);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Errors.Should().ContainKey("Length");
        await AssertOriginalImageAsync(image);
    }

    [Fact]
    public async Task DeleteReturnsBadRequestForEmptyImageId()
    {
        // Arrange
        var path = ImageUrl(QuizImageId.Empty());

        // Act
        using var response = await Client.DeleteAsync(path);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Errors.Should().ContainKey("ImageId");
        Storage.DeleteAttempts.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImageMutationKeepsTheOriginalRecordAndFileWhenStorageFails(bool replace)
    {
        // Arrange
        var image = await SeedImageAsync();
        Storage.FailOnSave = replace;
        Storage.FailOnDelete = !replace;
        using var request = CreateImageMutationRequest(replace, ImageUrl(image.Id));

        // Act
        using var response = await Client.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        Storage.SaveAttempts.Should().Be(replace ? 2 : 1);
        Storage.DeleteAttempts.Should().Be(replace ? 0 : 1);
        await AssertOriginalImageAsync(image);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImageMutationRestoresTheOriginalFileWhenDatabaseCommitFails(bool replace)
    {
        // Arrange
        var image = await SeedImageAsync();
        await DbContext.Database.ExecuteSqlRawAsync("""
            CREATE SEQUENCE quiz_image_commit_probe;
            CREATE FUNCTION reject_quiz_image_commit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                PERFORM nextval('quiz_image_commit_probe');
                RAISE EXCEPTION 'Forced quiz image failure at commit';
            END;
            $$;
            CREATE CONSTRAINT TRIGGER reject_quiz_image_commit
                AFTER UPDATE OR DELETE ON quiz_images DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW EXECUTE FUNCTION reject_quiz_image_commit();
            """);

        try
        {
            using var request = CreateImageMutationRequest(replace, ImageUrl(image.Id));

            // Act
            using var response = await Client.SendAsync(request);

            // Assert
            response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
            var commitWasAttempted = await DbContext.Database
                .SqlQueryRaw<bool>("SELECT is_called AS \"Value\" FROM quiz_image_commit_probe").SingleAsync();
            commitWasAttempted.Should().BeTrue();
            Storage.SaveAttempts.Should().Be(replace ? 2 : 1);
            Storage.DeleteAttempts.Should().Be(replace ? 0 : 1);
            await AssertOriginalImageAsync(image);
        }
        finally
        {
            await DbContext.Database.ExecuteSqlRawAsync("""
                DROP TRIGGER reject_quiz_image_commit ON quiz_images;
                DROP FUNCTION reject_quiz_image_commit();
                DROP SEQUENCE quiz_image_commit_probe;
                """);
        }
    }

    private static HttpRequestMessage CreateImageMutationRequest(bool replace, string path)
        => new(replace ? HttpMethod.Put : HttpMethod.Delete, path)
        {
            Content = replace ? CreateMultipartContent([50, 60, 70], "replacement.jpg") : null
        };

    private async Task<QuizImage> SeedImageAsync()
    {
        var image = QuizImagesTestData.Create(quiz.Id, "cover.png");
        DbContext.QuizImages.Add(image);
        await DbContext.SaveChangesAsync();
        using var bytes = new MemoryStream([10, 20, 30, 40]);
        await Storage.SaveAsync(ImagePath(image.Id, image.OriginalName), bytes, CancellationToken.None);
        return image;
    }

    private async Task AssertOriginalImageAsync(QuizImage image)
    {
        var stored = await DbContext.QuizImages.AsNoTracking().SingleAsync();
        stored.Id.Should().Be(image.Id);
        stored.OriginalName.Should().Be(image.OriginalName);
        var path = ImagePath(image.Id, image.OriginalName);
        Storage.SavedFiles.Keys.Should().ContainSingle().Which.Should().Be(path);
        Storage.SavedFiles[path].Should().Equal(10, 20, 30, 40);
    }

    private string ImageUrl(QuizImageId imageId) => $"/quizzes/{quiz.Id.Value}/images/{imageId.Value}";

    private string ImagePath(QuizImageId imageId, string name) => $"{quiz.Id.Value}/{imageId.Value}{Path.GetExtension(name)}";
}
