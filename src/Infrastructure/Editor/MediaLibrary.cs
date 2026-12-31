using System.Security.Cryptography;
using Application.Administration;
using Application.Common.Interfaces.Services;
using Application.Quizzes;
using Application.Quizzes.Editor;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Infrastructure.Administration;
using Infrastructure.Persistence;
using Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Editor;

public sealed class MediaLibrary(ApplicationDbContext db, ICurrentAccount actor, IMediaStore storage,
    TimeProvider clock, PublicationAccess access, EditorActivity activity, ImageProcessingQueue processing,
    MediaReader reader, IFileStorage legacy, AnalyticsCache cache, MediaStorageSettings settings) : IMediaLibrary
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private int Month => Now.Year * 100 + Now.Month;
    internal const int WriteBudget = 1_000_000;
    internal const int ReadBudget = 10_000_000;

    private async Task LockOwnerAsync(Guid owner, CancellationToken token)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""SELECT id FROM "AspNetUsers" WHERE id = {owner} FOR UPDATE""", token);
    }

    private async Task<(long Used, long Limit)> QuotaAsync(Guid owner, CancellationToken token)
    {
        var mb = await db.Users.Where(u => u.Id == owner).Select(u => u.StorageMb).SingleAsync(token)
                 ?? await db.PlatformSettings.Select(s => s.StorageMb).SingleAsync(token);
        var used = await db.MediaAssets.Where(a => a.OwnerId == owner).SumAsync(a => a.SizeBytes, token);
        used += await db.QuizImages.Where(i => i.Quiz!.OwnerId == owner).SumAsync(i => i.SizeBytes, token);
        return (used, mb * 1024L * 1024);
    }

    public async Task<object> ListAsync(ListOptions options, CancellationToken token)
    {
        var (used, limit) = await QuotaAsync(actor.Id, token);
        var page = await db.MediaAssets.AsNoTracking().Where(a => a.OwnerId == actor.Id && !a.Deleting && !a.Uploading)
            .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.SizeBytes, a.CreatedAt, a.UnusedSince }).PageAsync(options, token);
        return new { usedBytes = used, limitBytes = limit, page.Items, page.Total, page.PageNumber, page.PageSize };
    }

    public Task<StorageUsageReport> UsageAsync(CancellationToken token)
    {
        var month = Month;
        return cache.GetAsync(("storage", month), 15, () => LoadUsageAsync(month, token), token);
    }

    private async Task<StorageUsageReport> LoadUsageAsync(int month, CancellationToken token)
    {
        var usage = await db.StorageUsage.AsNoTracking().SingleOrDefaultAsync(u => u.Id == month, token);
        var bytes = await db.MediaAssets.GroupBy(a => a.ObjectKey).Select(g => g.Max(a => a.SizeBytes)).SumAsync(token);
        var reads = usage?.Reads ?? 0;
        var writes = usage?.Writes ?? 0;
        return new(bytes, reads, writes, month, bytes >= settings.CapacityBytes * 0.8 ||
            reads >= ReadBudget * 0.8 || writes >= WriteBudget * 0.8);
    }

    public async Task<Guid> ImportAsync(Guid imageId, bool lossless, CancellationToken token)
    {
        activity.Touch();
        byte[] encoded;
        using (await processing.EnterAsync(token))
            encoded = await EncodeLegacyAsync(imageId, lossless, token);
        return await StoreAsync(encoded, token);
    }

    private async Task<byte[]> EncodeLegacyAsync(Guid imageId, bool lossless, CancellationToken token)
    {
        // Old records have no cover/question assignment. Keep the source until the author verifies the copy.
        byte[] bytes;
        await using (var tx = await db.Database.BeginTransactionAsync(token))
        {
            await LockOwnerAsync(actor.Id, token);
            var image = await db.QuizImages.SingleOrDefaultAsync(i => i.Id == new QuizImageId(imageId) &&
                i.Quiz!.OwnerId == actor.Id && i.Quiz.DeletedAt == null, token) ?? throw EditorException.Missing();
            if (!QuizImageFilePath.HasSafeExtension(image.OriginalName)) throw EditorException.Invalid("Invalid image name.");
            try
            {
                await using var input = legacy.OpenRead(QuizImageFilePath.For(image));
                if (input.Length is < 1 or > QuizLimits.UploadBytes) throw EditorException.Invalid("Invalid image size.");
                bytes = new byte[input.Length];
                await input.ReadExactlyAsync(bytes, token);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                throw EditorException.Missing();
            }
            // Older migrations initialized size_bytes to zero. Account for the actual original before upload.
            image.SetSize(bytes.Length);
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
        }
        using var content = new MemoryStream(bytes, writable: false);
        return QuizImageEncoder.Encode(content, lossless);
    }

    public async Task<Guid> UploadAsync(Stream input, bool lossless, CancellationToken token)
    {
        activity.Touch();
        byte[] bytes;
        using (await processing.EnterAsync(token))
            bytes = QuizImageEncoder.Encode(input, lossless);
        return await StoreAsync(bytes, token);
    }

    private async Task<Guid> StoreAsync(byte[] bytes, CancellationToken token)
    {
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        await using var tx = await db.Database.BeginTransactionAsync(token);
        await LockOwnerAsync(actor.Id, token);
        var existing = await db.MediaAssets.SingleOrDefaultAsync(a => a.OwnerId == actor.Id && a.Hash == hash, token);
        if (existing != null)
        {
            if (existing.Uploading) throw EditorException.Conflict("File upload in progress.");
            if (existing.Deleting) throw EditorException.Conflict("File deletion in progress.");
            if (existing.UnusedSince != null) existing.UnusedSince = Now;
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return existing.Id;
        }
        var (used, limit) = await QuotaAsync(actor.Id, token);
        if (used + bytes.Length > limit) throw EditorException.Conflict("Storage quota exceeded.");
        var month = Month;
        var reserved = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO storage_usage (id, reads, writes) VALUES ({month}, 0, 1)
            ON CONFLICT (id) DO UPDATE SET writes = storage_usage.writes + 1
            WHERE storage_usage.writes < {WriteBudget * 9 / 10}
            """, token);
        var total = await db.MediaAssets.GroupBy(a => a.ObjectKey).Select(g => g.Max(a => a.SizeBytes)).SumAsync(token);
        if (reserved == 0 || total + bytes.Length > settings.CapacityBytes * 9 / 10)
            throw EditorException.Conflict("Platform storage budget reached.");
        var extension = QuizMedia.ContentType(bytes) == QuizMedia.Png ? "png" : "webp";
        var asset = new MediaAsset
        {
            OwnerId = actor.Id, ObjectKey = $"{Guid.NewGuid():N}.{extension}", Hash = hash,
            SizeBytes = bytes.Length, CreatedAt = Now, UnusedSince = Now, Uploading = true
        };
        db.MediaAssets.Add(asset);
        await db.SaveChangesAsync(token);
        // Reserve quota before network I/O. Pending files cannot be linked or read.
        await tx.CommitAsync(token);
        try
        {
            await storage.PutAsync(asset.ObjectKey, bytes, token);
        }
        catch (Exception ex) when (ex is IOException or Amazon.Runtime.AmazonClientException
            or Amazon.Runtime.AmazonServiceException or HttpRequestException or OperationCanceledException)
        {
            // A failed request may still have written the object. Queue idempotent deletion.
            await db.MediaAssets.Where(a => a.Id == asset.Id && a.Uploading)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Uploading, false)
                    .SetProperty(a => a.Deleting, true), CancellationToken.None);
            token.ThrowIfCancellationRequested();
            throw new EditorException(503, "Upload failed. File cleanup queued.");
        }
        await db.MediaAssets.Where(a => a.Id == asset.Id && a.Uploading && !a.Deleting)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Uploading, false)
                .SetProperty(a => a.UnusedSince, Now), CancellationToken.None);
        return asset.Id;
    }

    public async Task<AuthorizedImage> OpenAsync(Guid id, Guid? quizId, CancellationToken token, bool canPreviewCopy = false)
    {
        var assets = db.MediaAssets.AsNoTracking().Where(a => a.Id == id && !a.Deleting && !a.Uploading);
        if (quizId is { } quiz)
        {
            var versions = access.Visible(true).Where(v => v.QuizId == new QuizId(quiz));
            assets = assets.Where(a => versions.Any(v => v.CoverId == a.Id ||
                canPreviewCopy && v.AllowCopy && db.MediaLinks.Any(l => l.DocumentId == v.Id && l.AssetId == a.Id)));
        }
        else if (!actor.IsAdministrator) assets = assets.Where(a => a.OwnerId == actor.Id);
        var key = await assets.Select(a => a.ObjectKey).SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
        return new(id, ct => reader.ReadAsync(key, ct));
    }

    internal IQueryable<string> VersionKeys(Guid id, Guid versionId)
        => db.MediaAssets.Where(a => a.Id == id && !a.Deleting && !a.Uploading &&
            db.MediaLinks.Any(l => l.DocumentId == versionId && l.AssetId == a.Id))
            .Select(a => a.ObjectKey);

    internal AuthorizedImage ForPlay(Guid id, string? key)
    {
        if (key == null) throw EditorException.Missing();
        return new(id, ct => reader.ReadAsync(key, ct, playing: true));
    }

    public async Task<AuthorizedImage> OpenForVersionAsync(Guid id, Guid versionId, CancellationToken token)
        => ForPlay(id, await VersionKeys(id, versionId).SingleOrDefaultAsync(token));

    internal async Task ReplaceLinksAsync(Guid ownerId, QuizId quiz, Guid document, Guid[] ids, CancellationToken token)
    {
        var links = await db.MediaLinks.Where(l => l.QuizId == quiz && l.DocumentId == document).ToListAsync(token);
        if (links.Count == 0 && ids.Length == 0) return;
        var requested = ids.ToHashSet();
        var added = requested.Except(links.Select(l => l.AssetId)).ToArray();
        var removed = links.Where(l => !requested.Contains(l.AssetId)).ToArray();
        if (added.Length > 0)
        {
            var files = await db.MediaAssets.Where(a => a.OwnerId == ownerId && !a.Deleting && !a.Uploading && added.Contains(a.Id))
                .ToListAsync(token);
            if (files.Count != added.Length) throw EditorException.Missing();
            foreach (var asset in files)
            {
                asset.UnusedSince = null;
                db.MediaLinks.Add(new MediaLink { QuizId = quiz, DocumentId = document, AssetId = asset.Id });
            }
        }
        if (removed.Length == 0) return;
        db.MediaLinks.RemoveRange(removed);
        var removedIds = removed.Select(l => l.AssetId).ToArray();
        // A different quiz can be purged while a draft or an old publication releases its last link.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT id FROM media_assets WHERE id = ANY({removedIds}) ORDER BY id FOR UPDATE
            """, token);
        var unused = await db.MediaAssets.Where(a => removedIds.Contains(a.Id) &&
            !db.MediaLinks.Any(l => l.AssetId == a.Id && l.DocumentId != document)).ToListAsync(token);
        foreach (var asset in unused) asset.UnusedSince = Now;
    }

    internal async Task<QuizDocument> CopyAsync(QuizDocument doc, Guid ownerId, CancellationToken token)
    {
        var ids = doc.Assets();
        if (ids.Length == 0 || ownerId == actor.Id) return doc;
        var sources = await db.MediaAssets.Where(a => a.OwnerId == ownerId && ids.Contains(a.Id) && !a.Deleting && !a.Uploading)
            .ToListAsync(token);
        if (sources.Count != ids.Length) throw EditorException.Missing();
        var hashes = sources.Select(a => a.Hash).ToArray();
        var existing = await db.MediaAssets.Where(a => a.OwnerId == actor.Id && hashes.Contains(a.Hash))
            .ToDictionaryAsync(a => a.Hash, token);
        var (used, limit) = await QuotaAsync(actor.Id, token);
        var map = new Dictionary<Guid, Guid>();
        foreach (var source in sources)
        {
            if (!existing.TryGetValue(source.Hash, out var asset))
            {
                used += source.SizeBytes;
                if (used > limit) throw EditorException.Conflict("Storage quota exceeded.");
                // Objects are immutable. Each owner has a separate entitlement and quota.
                asset = new MediaAsset { OwnerId = actor.Id, ObjectKey = source.ObjectKey, Hash = source.Hash,
                    SizeBytes = source.SizeBytes, CreatedAt = Now };
                db.MediaAssets.Add(asset);
            }
            if (asset.Uploading) throw EditorException.Conflict("File upload in progress.");
            if (asset.Deleting) throw EditorException.Conflict("File deletion in progress.");
            map[source.Id] = asset.Id;
        }
        await db.SaveChangesAsync(token);
        return doc.MapImages(image => image with { AssetId = map[image.AssetId] });
    }
}
