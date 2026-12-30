using Application.Common.Interfaces.Services;

namespace Tests.Common;

public sealed class TestFileStorage : IFileStorage
{
    private readonly Dictionary<string, byte[]> savedFiles = new();

    public IReadOnlyDictionary<string, byte[]> SavedFiles => savedFiles;
    public int SaveAttempts { get; private set; }
    public int DeleteAttempts { get; private set; }
    public bool FailOnSave { get; set; }
    public bool FailOnDelete { get; set; }

    public Stream OpenRead(string relativePath) => savedFiles.TryGetValue(relativePath, out var bytes)
        ? new MemoryStream(bytes, writable: false) : throw new FileNotFoundException();

    public async Task SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken)
        => savedFiles.Add(relativePath, await ReadAsync(content, cancellationToken));

    public async Task<IFileStorageChange> StageReplacementAsync(
        string currentPath, string replacementPath, Stream content, CancellationToken cancellationToken)
    {
        var bytes = await ReadAsync(content, cancellationToken);
        if (currentPath != replacementPath && savedFiles.ContainsKey(replacementPath))
        {
            throw new IOException("The replacement path already exists.");
        }

        savedFiles.Remove(currentPath, out var previous);
        savedFiles.Add(replacementPath, bytes);
        return new TestFileStorageChange(() =>
        {
            savedFiles.Remove(replacementPath);
            if (previous is not null)
            {
                savedFiles.Add(currentPath, previous);
            }
        });
    }

    public IFileStorageChange StageDeletion(string relativePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DeleteAttempts++;
        if (FailOnDelete)
        {
            throw new IOException("Simulated file storage deletion failure.");
        }

        savedFiles.Remove(relativePath, out var previous);
        return new TestFileStorageChange(() =>
        {
            if (previous is not null)
            {
                savedFiles.Add(relativePath, previous);
            }
        });
    }

    private async Task<byte[]> ReadAsync(Stream content, CancellationToken cancellationToken)
    {
        SaveAttempts++;
        if (FailOnSave)
        {
            throw new IOException("Simulated file storage failure.");
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }

    public void Reset()
    {
        savedFiles.Clear();
        SaveAttempts = 0;
        DeleteAttempts = 0;
        FailOnSave = false;
        FailOnDelete = false;
    }

    private sealed class TestFileStorageChange(Action rollback) : IFileStorageChange
    {
        private bool complete;

        public void Complete() => complete = true;

        public void Dispose()
        {
            if (!complete)
            {
                rollback();
            }
        }
    }
}
