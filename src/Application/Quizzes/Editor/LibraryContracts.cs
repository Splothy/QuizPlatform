using Application.Administration;

namespace Application.Quizzes.Editor;

public interface ILibraryQueries
{
    Task<object> CategoriesAsync(CancellationToken token);
    Task<DraftResult> DraftAsync(Guid id, CancellationToken token);
    Task<object> MineAsync(ListOptions options, bool trash, Guid? quizId, CancellationToken token);
    Task<object> CatalogAsync(ListOptions options, Guid[] categoryId, int? min, int? max,
        bool untimed, Guid? viewer, bool saved, Guid[] quizIds, CancellationToken token);
    Task<object> PageAsync(Guid id, Guid? viewer, CancellationToken token);
    Task<object> DuplicatePreviewAsync(Guid id, CancellationToken token);
    Task<object> VersionsAsync(Guid id, CancellationToken token);
}

public interface IQuizTrash
{
    Task MoveAsync(Guid id, CancellationToken token);
    Task RestoreAsync(Guid id, CancellationToken token);
    Task PurgeAsync(Guid id, CancellationToken token);
}

public sealed record StorageUsageReport(long Bytes, long Reads, long Writes, int Month, bool Warning);

// Resolve access for this request before deciding whether the body is needed.
public sealed record AuthorizedImage(Guid Id, Func<CancellationToken, Task<byte[]>> ReadAsync);

public interface IMediaLibrary
{
    Task<object> ListAsync(ListOptions options, CancellationToken token);
    Task<StorageUsageReport> UsageAsync(CancellationToken token);
    Task<Guid> ImportAsync(Guid imageId, bool lossless, CancellationToken token);
    Task<Guid> UploadAsync(Stream input, bool lossless, CancellationToken token);
    Task<AuthorizedImage> OpenAsync(Guid id, Guid? quizId, CancellationToken token, bool canPreviewCopy = false);
    Task<AuthorizedImage> OpenForVersionAsync(Guid id, Guid versionId, CancellationToken token);
}

public interface IMediaCleanup
{
    Task<int> CleanOwnedAsync(Guid owner, Guid? asset, CancellationToken token);
}
