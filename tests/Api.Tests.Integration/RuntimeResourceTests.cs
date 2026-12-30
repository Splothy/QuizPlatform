using Application.Quizzes.Editor;
using Infrastructure.Administration;
using Infrastructure.Editor;
using Infrastructure.Live;
using SkiaSharp;
using Xunit;

namespace Api.Tests.Integration;

public sealed class RuntimeResourceTests
{
    [Fact]
    public void Reads_both_cgroup_hierarchies_and_uses_interval_throttling()
    {
        var v1 = new Dictionary<string, string>
        {
            ["memory/memory.usage_in_bytes"] = "110000000",
            ["memory/memory.max_usage_in_bytes"] = "135000000",
            ["memory/memory.limit_in_bytes"] = "536870912",
            ["cpu/cpu.cfs_quota_us"] = "10000", ["cpu/cpu.cfs_period_us"] = "100000",
            ["cpu/cpu.stat"] = "nr_periods 100\nnr_throttled 40\nthrottled_time 1234"
        };
        var first = ContainerSample.Read(path => v1.GetValueOrDefault(path));
        Assert.Equal(new ContainerSample(110000000, 135000000, 536870912, 0.1, 100, 40), first);
        var v2 = new Dictionary<string, string>
        {
            ["memory.current"] = "123", ["memory.peak"] = "234", ["memory.max"] = "max",
            ["cpu.max"] = "200000 100000", ["cpu.stat"] = "usage_usec 42\nnr_periods 108\nnr_throttled 42"
        };
        var second = ContainerSample.Read(path => v2.GetValueOrDefault(path));
        Assert.Equal(new ContainerSample(123, 234, null, 2, 108, 42), second);
        Assert.Equal(25, second.ThrottlingSince(first));
        Assert.Null(second.ThrottlingSince(second));
        Assert.Null(first.ThrottlingSince(second));
        v1["memory/memory.limit_in_bytes"] = "9223372036854771712";
        v1["cpu/cpu.cfs_quota_us"] = "-1";
        var unlimited = ContainerSample.Read(path => v1.GetValueOrDefault(path));
        Assert.Null(unlimited.Cores);
        Assert.Null(unlimited.Limit);
        Assert.Equal(new ContainerSample(null, null, null, null, null, null), ContainerSample.Read(_ => null));
    }

    [Fact]
    public async Task Image_queue_rejects_overflow_and_releases_cancelled_slots()
    {
        using var queue = new ImageProcessingQueue();
        using var stop = new CancellationTokenSource();
        using (await queue.EnterAsync(default))
        {
            var waiting = Enumerable.Range(0, ImageProcessingQueue.MaxWaiting)
                .Select(_ => queue.EnterAsync(stop.Token)).ToArray();
            Assert.Equal(1, queue.Processing);
            Assert.Equal(waiting.Length, queue.Waiting);
            var error = await Assert.ThrowsAsync<EditorException>(() => queue.EnterAsync(default));
            Assert.Equal(503, error.Status);
            await stop.CancelAsync();
            foreach (var item in waiting) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => item);
            Assert.Equal(0, queue.Waiting);
        }
        Assert.Equal(0, queue.Processing);
        using var available = await queue.EnterAsync(default);
        Assert.Equal(1, queue.Processing);
    }

    [Fact]
    public async Task Object_reads_require_the_entire_file_and_bound_the_buffer()
    {
        using var input = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<IOException>(() => R2MediaStore.ReadImageAsync(input, -1, default));
        await Assert.ThrowsAsync<IOException>(() => R2MediaStore.ReadImageAsync(input, long.MaxValue, default));
        Assert.Equal(input.ToArray(), await R2MediaStore.ReadImageAsync(input, 3, default));
        input.Position = 0;
        await Assert.ThrowsAsync<EndOfStreamException>(() => R2MediaStore.ReadImageAsync(input, 4, default));
    }

    [Theory]
    [InlineData(4000, 3000, 1600, 1200)]
    [InlineData(900, 2400, 600, 1600)]
    [InlineData(120, 80, 120, 80)]
    public void Jpeg_is_encoded_as_webp_at_the_expected_size(int w, int h, int width, int height)
    {
        using var image = new SKBitmap(w, h);
        image.Erase(SKColors.Green);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 80);
        using var input = jpeg.AsStream();
        using var output = new MemoryStream(QuizImageEncoder.Encode(input, lossless: false));
        using var codec = SKCodec.Create(output);
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        Assert.Equal(width, codec.Info.Width);
        Assert.Equal(height, codec.Info.Height);
    }

    [Fact]
    public void Cache_skips_oversized_and_finished_rooms()
    {
        using var cache = new LiveContentCache();
        var id = Guid.NewGuid();
        var version = Guid.NewGuid();
        cache.Decode(id, version, "{}", "[]", false, new());
        Assert.Null(cache.Get(id));
        var huge = "{\"description\":\"" + new string('a', 2 * 1024 * 1024) + "\"}";
        var decoded = cache.Decode(id, version, huge, "[]", true, new());
        Assert.NotNull(decoded.Document.Description);
        Assert.Null(cache.Get(id));
        Assert.Equal(0, cache.Usage.Value);
        var entry = cache.Decode(id, version, "{}", "[]", true, new());
        Assert.Same(entry, cache.Get(id));
        Assert.True(cache.Usage.Value > 0);
        cache.Remove(id);
        Assert.Equal(0, cache.Count);
    }
}
