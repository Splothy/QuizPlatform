using FluentAssertions;
using Infrastructure.Services;
using Infrastructure.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Api.Tests.Integration;

public sealed class LocalFileStorageTests
{
    [Theory]
    [InlineData("cover.png", true)]
    [InlineData("cover.png", false)]
    [InlineData("cover.jpg", true)]
    [InlineData("cover.jpg", false)]
    [InlineData(null, true)]
    [InlineData(null, false)]
    public async Task StagedFileChangesCanBeCommittedOrRolledBack(string? replacementName, bool commit)
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory("quizplatform-files-");
        try
        {
            var storage = new LocalFileStorage(
                Options.Create(new FileStorageSettings { RootPath = directory.FullName }),
                NullLogger<LocalFileStorage>.Instance);
            const string originalPath = "quiz/cover.png";
            const string prefix = "quiz/";
            var replacementPath = prefix + replacementName;
            byte[] originalBytes = [10, 20];
            byte[] replacementBytes = [30, 40];
            using var originalFile = new MemoryStream(originalBytes);
            using var newFile = new MemoryStream(replacementBytes);
            await storage.SaveAsync(originalPath, originalFile, CancellationToken.None);

            // Act
            using (var staged = replacementName is null
                ? storage.StageDeletion(originalPath, CancellationToken.None)
                : await storage.StageReplacementAsync(originalPath, replacementPath, newFile, CancellationToken.None))
            {
                if (commit)
                {
                    staged.Complete();
                }
            }

            // Assert
            var remaining = Directory.GetFiles(directory.FullName, "*", SearchOption.AllDirectories);
            if (commit && replacementName is null)
            {
                remaining.Should().BeEmpty();
            }
            else
            {
                var expectedPath = Path.GetFullPath(commit ? replacementPath : originalPath, directory.FullName);
                remaining.Should().ContainSingle().Which.Should().Be(expectedPath);
                var bytes = await File.ReadAllBytesAsync(expectedPath);
                bytes.Should().Equal(commit ? replacementBytes : originalBytes);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
