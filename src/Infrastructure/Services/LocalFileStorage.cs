using Application.Common.Interfaces.Services;
using Infrastructure.Settings;
using Microsoft.Extensions.Options;

namespace Infrastructure.Services;

public sealed class LocalFileStorage(IOptions<FileStorageSettings> settings) : IFileStorage
{
    private readonly string root = Path.GetFullPath(settings.Value.RootPath);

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
}
