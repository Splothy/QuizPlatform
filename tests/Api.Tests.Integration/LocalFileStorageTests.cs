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
            var replacementPath = replacementName is null ? null : $"quiz/{replacementName}";
            byte[] originalBytes = [10, 20];
            byte[] replacementBytes = [30, 40];
            using var originalFile = new MemoryStream(originalBytes);
            using var newFile = new MemoryStream(replacementBytes);
            await storage.SaveAsync(originalPath, originalFile, CancellationToken.None);
            using (var source = storage.OpenRead(originalPath))
            {
                var data = new byte[originalBytes.Length];
                await source.ReadExactlyAsync(data);
                data.Should().Equal(originalBytes);
            }
            Assert.Throws<ArgumentException>(() => storage.OpenRead("../outside.png"));

            // Act
            using (var staged = replacementPath is null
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
            var expectedPath = commit ? replacementPath : originalPath;
            if (expectedPath is null)
            {
                remaining.Should().BeEmpty();
            }
            else
            {
                var fullPath = Path.GetFullPath(expectedPath, directory.FullName);
                remaining.Should().Equal(fullPath);
                var bytes = await File.ReadAllBytesAsync(fullPath);
                bytes.Should().Equal(commit ? replacementBytes : originalBytes);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
