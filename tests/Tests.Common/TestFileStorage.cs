using Application.Common.Interfaces.Services;

namespace Tests.Common;

public sealed class TestFileStorage : IFileStorage
{
    private readonly Dictionary<string, byte[]> savedFiles = new();

    public IReadOnlyDictionary<string, byte[]> SavedFiles => savedFiles;
    public int SaveAttempts { get; private set; }
    public bool FailOnSave { get; set; }

    public async Task SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken)
    {
        SaveAttempts++;
        if (FailOnSave)
        {
            throw new IOException("Simulated file storage failure.");
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        savedFiles.Add(relativePath, buffer.ToArray());
    }

    public void Reset()
    {
        savedFiles.Clear();
        SaveAttempts = 0;
        FailOnSave = false;
    }
}
