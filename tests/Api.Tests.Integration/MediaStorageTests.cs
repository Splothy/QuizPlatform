using System.Net.Http.Json;
using System.Text.Json;
using Application.Quizzes;
using Application.Quizzes.Editor;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Infrastructure.Editor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Tests.Common;
using Xunit;
using Xunit.Abstractions;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class MediaStorageTests(IntegrationTestWebFactory factory, ITestOutputHelper output) : QuizApiTest(factory)
{
    private TestMediaStore Store => Factory.Services.GetRequiredService<TestMediaStore>();

    [Fact]
    public async Task AFullQuestionCanReplaceThePreviousSevenLargeImagesWithoutRereadingThem()
    {
        var reader = Factory.Services.GetRequiredService<MediaReader>();
        var store = Store;
        var before = store.Reads;
        var keys = Enumerable.Range(0, 14).Select(_ => Guid.NewGuid().ToString("N")).ToArray();
        try
        {
            foreach (var group in keys.Chunk(7))
            {
                foreach (var key in group)
                    await store.PutAsync(key, new byte[QuizLimits.ImageBytes], default);
                var files = await Task.WhenAll(group.Select(key => reader.ReadAsync(key, default, playing: true)));
                for (var i = 0; i < group.Length; ++i)
                    Assert.Same(files[i], await reader.ReadAsync(group[i], default, playing: true));
            }
            Assert.Equal(before + keys.Length, store.Reads);
        }
        finally
        {
            foreach (var key in keys) await store.DeleteAsync(key, default);
        }
    }

    [Fact]
    public async Task CoverRevalidationChecksPublicationWithoutReadingOrChargingStorage()
    {
        using var owner = await Member();
        using var guest = Guest();
        var id = await Upload(owner);
        var draft = await Create(owner, (await Document()) with { Cover = new(id) });
        var publication = await Publish(owner, draft);
        var path = $"{Root}/{draft.Id}/media/{id}";
        using var library = await owner.GetAsync("/api/media/" + id);
        Assert.True(library.Headers.CacheControl?.NoStore);
        Assert.Null(library.Headers.ETag);
        using var first = await guest.GetAsync(path);
        Assert.Equal(OK, first.StatusCode);
        var tag = first.Headers.ETag!.ToString();
        var before = Store.Reads;
        var usage = await DbContext.StorageUsage.SumAsync(u => u.Reads);
        foreach (var value in new[] { tag, $"\"old\", W/{tag}", "*" })
        {
            using var check = await ConditionalGet(guest, path, value);
            Assert.Equal(NotModified, check.StatusCode);
            Assert.Empty(await check.Content.ReadAsByteArrayAsync());
            Assert.Equal(first.Headers.ETag, check.Headers.ETag);
            foreach (var headers in new[] { first.Headers, check.Headers })
            {
                Assert.True(headers.CacheControl?.Private);
                Assert.True(headers.CacheControl?.NoCache);
                Assert.True(headers.CacheControl?.MustRevalidate);
                Assert.False(headers.CacheControl?.NoStore);
                Assert.Contains("Cookie", headers.Vary);
            }
        }
        Assert.Equal(before, Store.Reads);
        Assert.Equal(usage, await DbContext.StorageUsage.SumAsync(u => u.Reads));
        using var stale = await ConditionalGet(guest, path, "\"old\"");
        Assert.Equal(OK, stale.StatusCode);
        Assert.Equal(await first.Content.ReadAsByteArrayAsync(), await stale.Content.ReadAsByteArrayAsync());
        await Publish(owner, draft with { Revision = publication.Revision }, "private");
        using var denied = await ConditionalGet(guest, path, tag);
        Assert.Equal(NotFound, denied.StatusCode);
        Assert.Null(denied.Headers.ETag);
        Assert.True(denied.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task GraphicCoverAndQuestionShareOneSmallerPixelExactImage()
    {
        using var owner = await Member();
        using var bitmap = new SKBitmap(960, 540);
        bitmap.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { IsAntialias = true })
        {
            for (var i = 0; i < 12; i++)
            {
                paint.Color = i % 2 == 0 ? SKColors.Navy : new SKColor(25, 170, 80, 149);
                canvas.DrawCircle(40 + 80 * i, 270, 36, paint);
                canvas.DrawRect(80 * i, 380, 1, 90, paint);
            }
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var previous = bitmap.Encode(SKEncodedImageFormat.Webp, 80);
        async Task<Guid> UploadCover(string query)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(png.ToArray()), "file", "cover.png");
            return (await Read<JsonElement>(await owner.PostAsync("/api/media" + query, form))).GetProperty("id").GetGuid();
        }

        var image = await UploadCover("");
        Assert.Equal(image, await UploadCover("?lossless=true"));
        var question = Question() with { Image = new(image, "Diagram") };
        var draft = await Create(owner, (await Document()) with { Cover = new(image), Questions = [question] });
        await Publish(owner, draft);
        using var guest = Guest();
        using var response = await guest.GetAsync($"{Root}/{draft.Id}/media/{image}");
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadAsByteArrayAsync();
        output.WriteLine($"IMAGE png={png.Size} previous={previous.Size} stored={data.Length}");
        using var codec = SKCodec.Create(new MemoryStream(data));
        Assert.Equal(codec.EncodedFormat == SKEncodedImageFormat.Png ? "image/png" : "image/webp",
            response.Content.Headers.ContentType!.MediaType);
        Assert.True(data.Length < png.Size && data.Length < previous.Size);
        Assert.Equal(data.Length, await DbContext.MediaAssets.Where(a => a.Id == image).Select(a => a.SizeBytes).SingleAsync());
        using var source = SKBitmap.Decode(png);
        using var result = SKBitmap.Decode(data);
        Assert.Equal(source.Info.Size, result.Info.Size);
        Assert.True(source.GetPixelSpan().SequenceEqual(result.GetPixelSpan()));
    }

    [Fact]
    public async Task StrictUploadRejectsResizingWithoutReservingStorage()
    {
        using var owner = await Member();
        using var bitmap = new SKBitmap(1601, 64);
        bitmap.Erase(SKColors.Blue);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(png.ToArray()), "file", "wide.png");
        var before = Store.Count;
        var response = await owner.PostAsync("/api/media", form);
        Assert.Equal(BadRequest, response.StatusCode);
        Assert.Contains("file", await response.Content.ReadAsStringAsync());
        Assert.Equal(before, Store.Count);
        Assert.Equal(0, (await Read<JsonElement>(await owner.GetAsync("/api/media"))).GetProperty("usedBytes").GetInt64());
        var id = (await Read<JsonElement>(await owner.PostAsync("/api/media?lossless=false", form))).GetProperty("id").GetGuid();
        using var resized = SKBitmap.Decode(await owner.GetByteArrayAsync($"/api/media/{id}"));
        Assert.Equal(1600, resized.Width);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParallelPurgesReleaseOnlyTheLastReference(bool differentOwners)
    {
        using var author = await Member();
        using var other = await Member();
        var file = await Upload(author);
        var doc = (await Document()) with { Cover = new(file) };
        var quiz = await Create(author, doc);
        var published = await Publish(author, quiz);
        var first = $"{Root}/{quiz.Id}";
        var copier = differentOwners ? other : author;
        var copy = await Read<DraftResult>(await copier.PostAsJsonAsync(first + "/duplicate",
            new { published.VersionId, questionIds = doc.Questions!.Select(q => q.Id) }));
        var second = $"{Root}/{copy.Id}";
        var key = await DbContext.MediaAssets.Where(a => a.Id == file).Select(a => a.ObjectKey).SingleAsync();
        Assert.Equal(differentOwners ? 2 : 1, await DbContext.MediaAssets.CountAsync(a => a.ObjectKey == key));
        var before = Store.Count;
        Assert.Equal(NoContent, (await author.DeleteAsync(first)).StatusCode);
        Assert.Equal(NoContent, (await copier.DeleteAsync(second)).StatusCode);
        var results = await Task.WhenAll(author.DeleteAsync(first + "/permanent"), copier.DeleteAsync(second + "/permanent"));
        Assert.All(results, response => Assert.Equal(NoContent, response.StatusCode));
        Assert.False(await DbContext.MediaAssets.AnyAsync(a => a.ObjectKey == key));
        Assert.Equal(before - 1, Store.Count);
    }

    [Fact]
    public async Task PurgeAndDraftEditCannotLeaveAnUnreferencedFileWithoutACleanupDate()
    {
        using var author = await Member();
        var asset = await Upload(author);
        var doc = (await Document()) with { Cover = new(asset) };
        var first = await Create(author, doc);
        var second = await Create(author, doc with { Title = "Second draft" });
        var path = $"{Root}/{first.Id}";
        Assert.Equal(NoContent, (await author.DeleteAsync(path)).StatusCode);
        var changes = await Task.WhenAll(author.DeleteAsync(path + "/permanent"),
            Save(author, second, second.Document with { Cover = null }));
        Assert.All(changes, r => r.EnsureSuccessStatusCode());
        Assert.False(await DbContext.MediaLinks.AnyAsync(l => l.AssetId == asset));
        Assert.False(await DbContext.MediaAssets.AnyAsync(a => a.Id == asset && a.UnusedSince == null));
    }

    [Fact]
    public async Task LegacyImportChecksTheRealFilePreservesOriginalAndDoesNotPublish()
    {
        var files = Factory.Services.GetRequiredService<TestFileStorage>();
        var quiz = Quiz.New(QuizId.New(), "Original", "Legacy", QuizSettings.Empty(),
            Infrastructure.Persistence.Configurations.AccountsConfiguration.OwnerId);
        var image = QuizImage.New(QuizImageId.New(), "original.png", quiz.Id);
        var broken = QuizImage.New(QuizImageId.New(), "broken.png", quiz.Id);
        DbContext.Quizzes.Add(quiz);
        DbContext.QuizImages.AddRange(image, broken);
        await DbContext.SaveChangesAsync();
        var path = QuizImageFilePath.For(image);
        var url = "/api/media/import/" + image.Id;
        using var other = await Member();
        Assert.Equal(NotFound, (await Client.PostAsync(url, null)).StatusCode);
        using var bitmap = new SKBitmap(48, 48);
        bitmap.Erase(SKColors.Teal);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        await files.SaveAsync(path, new MemoryStream(png.ToArray()), default);
        await files.SaveAsync(QuizImageFilePath.For(broken), new MemoryStream([1, 2, 3]), default);
        Assert.Equal(BadRequest, (await Client.PostAsync("/api/media/import/" + broken.Id, null)).StatusCode);
        Assert.Equal(NotFound, (await other.PostAsync(url, null)).StatusCode);
        var asset = (await Read<JsonElement>(await Client.PostAsync(url, null))).GetProperty("id").GetGuid();
        Assert.Equal(asset, (await Read<JsonElement>(await Client.PostAsync(url + "?lossless=true", null))).GetProperty("id").GetGuid());
        Assert.Equal(png.Size, (await DbContext.QuizImages.AsNoTracking().SingleAsync(i => i.Id == image.Id)).SizeBytes);
        Assert.Equal(png.ToArray(), files.SavedFiles[path]);
        Assert.Equal(NotFound, (await other.GetAsync("/api/media/" + asset)).StatusCode);
        var data = await Client.GetByteArrayAsync("/api/media/" + asset);
        Assert.True(data.AsSpan(8, 4).SequenceEqual("WEBP"u8));
        Assert.True(data.AsSpan(12, 4).SequenceEqual("VP8L"u8));
        using var decoded = SKBitmap.Decode(data);
        Assert.True(bitmap.GetPixelSpan().SequenceEqual(decoded.GetPixelSpan()));
        output.WriteLine($"IMAGE solidPng={png.Size} losslessWebp={data.Length}");
        var draft = await Read<DraftResult>(await Client.GetAsync($"{Root}/{quiz.Id}/draft"));
        Assert.Null(draft.PublishedId);
        Assert.Null(draft.Document.Cover);
        (await Save(Client, draft, draft.Document with { Cover = new(asset) })).EnsureSuccessStatusCode();
        Assert.True(await DbContext.MediaLinks.AnyAsync(l => l.AssetId == asset && l.QuizId == quiz.Id));
    }

    [Fact, Trait("Category", "Load")]
    public async Task ConcurrentReadsAreAuthorizedIndividuallyAndMeteredOncePerStorageRequest()
    {
        using var owner = await Member();
        using var stranger = Guest();
        using var member = await Member();
        var image = await Upload(owner);
        var draft = await Create(owner, (await Document()) with { Cover = new(image) });
        await Publish(owner, draft);
        var publicPath = $"{Root}/{draft.Id}/media/{image}";
        var privatePath = "/api/media/" + image;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = Store;
        var reads = store.Reads;
        var before = await DbContext.StorageUsage.SumAsync(u => u.Reads);
        store.BeforeRead = () => { entered.TrySetResult(); return release.Task; };
        try
        {
            var first = owner.GetByteArrayAsync(privatePath);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(Unauthorized, (await stranger.GetAsync(privatePath)).StatusCode);
            Assert.Equal(NotFound, (await member.GetAsync(privatePath)).StatusCode);
            var burst = Enumerable.Range(0, 249).Select(_ => stranger.GetByteArrayAsync(publicPath)).ToArray();
            await Task.Delay(300);
            release.SetResult();
            var files = await Task.WhenAll(burst.Append(first));
            Assert.All(files, bytes => Assert.Equal(files[0], bytes));
            var transfers = store.Reads - reads;
            output.WriteLine($"250 authorized requests, {transfers} object reads");
            Assert.InRange(transfers, 1, 249);
            Assert.Equal(transfers, await DbContext.StorageUsage.SumAsync(u => u.Reads) - before);
            store.BeforeRead = () => throw new IOException("Offline");
            Assert.Equal(ServiceUnavailable, (await owner.GetAsync(privatePath)).StatusCode);
            store.BeforeRead = null;
            Assert.Equal(OK, (await owner.GetAsync(privatePath)).StatusCode);
            Assert.Equal(transfers + 2, await DbContext.StorageUsage.SumAsync(u => u.Reads) - before);
        }
        finally
        {
            store.BeforeRead = null;
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task ReadBudgetStopsNewMediaGamesButKeepsExistingFilesReadable()
    {
        using var owner = await Member();
        var image = await Upload(owner);
        var withImage = await Create(owner, (await Document()) with { Cover = new(image) });
        var plain = await Create(owner, await Document());
        await Publish(owner, withImage);
        await Publish(owner, plain);
        var month = DateTime.UtcNow.Year * 100 + DateTime.UtcNow.Month;
        var row = DbContext.StorageUsage.Where(u => u.Id == month);
        var initial = await row.Select(u => u.Reads).SingleAsync();
        try
        {
            await row.ExecuteUpdateAsync(s => s.SetProperty(u => u.Reads, 8_999_999L));
            Assert.True((await Read<JsonElement>(await Client.GetAsync("/api/admin/storage"))).GetProperty("warning").GetBoolean());
            var config = new { live = new { } };
            var path = $"{Root}/{withImage.Id}/runs";
            var run = (await Read<JsonElement>(await owner.PostAsJsonAsync(path, config))).GetProperty("run").GetProperty("id");
            Assert.Equal(OK, (await owner.GetAsync("/api/media/" + image)).StatusCode);
            Assert.Equal(9_000_000, await row.Select(u => u.Reads).SingleAsync());
            (await Client.PostAsJsonAsync($"/api/admin/runs/{run}/stop", new { })).EnsureSuccessStatusCode();
            Assert.Equal(ServiceUnavailable, (await owner.PostAsJsonAsync(path, config)).StatusCode);
            (await owner.PostAsJsonAsync($"{Root}/{plain.Id}/runs", config)).EnsureSuccessStatusCode();
            Assert.Equal(OK, (await owner.GetAsync("/api/media/" + image)).StatusCode);
        }
        finally { await row.ExecuteUpdateAsync(s => s.SetProperty(u => u.Reads, initial)); }
    }
}
