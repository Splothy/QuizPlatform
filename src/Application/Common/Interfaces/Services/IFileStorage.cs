namespace Application.Common.Interfaces.Services;

public interface IFileStorage
{
    Stream OpenRead(string relativePath);

    Task SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken);

    Task<IFileStorageChange> StageReplacementAsync(
        string currentPath, string replacementPath, Stream content, CancellationToken cancellationToken);

    IFileStorageChange StageDeletion(string relativePath, CancellationToken cancellationToken);
}
