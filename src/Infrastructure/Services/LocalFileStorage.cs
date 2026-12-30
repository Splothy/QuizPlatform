using Application.Common.Interfaces.Services;
using Infrastructure.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Infrastructure.Services;

public sealed class LocalFileStorage(IOptions<FileStorageSettings> settings, ILogger<LocalFileStorage> logger)
    : IFileStorage
{
    private readonly string root = Path.GetFullPath(settings.Value.RootPath);

    public Stream OpenRead(string relativePath) => File.OpenRead(GetDestination(relativePath));

    public async Task SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken)
    {
        var destination = GetDestination(relativePath);
        var directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, Path.GetRandomFileName());

        var output = new FileStream(temporaryPath, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Options = FileOptions.Asynchronous
        });

        try
        {
            await using (output)
            {
                await content.CopyToAsync(output, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destination);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    public async Task<IFileStorageChange> StageReplacementAsync(
        string currentPath, string replacementPath, Stream content, CancellationToken cancellationToken)
    {
        var destination = GetDestination(replacementPath);
        var change = MoveToBackup(currentPath, cancellationToken);

        try
        {
            await SaveAsync(replacementPath, content, cancellationToken);
            change.ReplacementPath = destination;
            return change;
        }
        catch
        {
            change.Dispose();
            throw;
        }
    }

    public IFileStorageChange StageDeletion(string relativePath, CancellationToken cancellationToken)
        => MoveToBackup(relativePath, cancellationToken);

    private LocalFileStorageChange MoveToBackup(string relativePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var original = GetDestination(relativePath);
        var backup = Path.Combine(Path.GetDirectoryName(original)!, Path.GetRandomFileName());

        try
        {
            File.Move(original, backup);
            return new LocalFileStorageChange(original, backup, logger);
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new LocalFileStorageChange(original, null, logger);
        }
    }

    private string GetDestination(string relativePath)
    {
        if (Path.IsPathRooted(relativePath))
        {
            throw new ArgumentException("The file path must be relative.", nameof(relativePath));
        }

        var destination = Path.GetFullPath(relativePath, root);
        var resolvedRelativePath = Path.GetRelativePath(root, destination);
        if (resolvedRelativePath is "." or ".."
            || Path.IsPathRooted(resolvedRelativePath)
            || resolvedRelativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new ArgumentException("The file path must point inside the storage directory.", nameof(relativePath));
        }

        return destination;
    }

    private sealed class LocalFileStorageChange(string original, string? backup, ILogger logger) : IFileStorageChange
    {
        private bool complete;

        public string? ReplacementPath { get; set; }

        public void Complete() => complete = true;

        public void Dispose()
        {
            if (!complete)
            {
                if (ReplacementPath is not null)
                {
                    File.Delete(ReplacementPath);
                }

                if (backup is not null)
                {
                    File.Move(backup, original);
                }

                return;
            }

            if (backup is not null)
            {
                try
                {
                    File.Delete(backup);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning("Could not remove quiz image backup ({ErrorType}).", exception.GetType().Name);
                }
            }
        }
    }
}
