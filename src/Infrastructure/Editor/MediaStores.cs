using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Application.Quizzes.Editor;
using Domain.Quizzes.Editor;
using Infrastructure.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace Infrastructure.Editor;

public sealed class LocalMediaStore(IOptions<FileStorageSettings> settings) : IMediaStore
{
    private readonly string root = Path.Combine(settings.Value.RootPath, "library");

    public Task PutAsync(string key, byte[] bytes, CancellationToken token)
    {
        Directory.CreateDirectory(root);
        return File.WriteAllBytesAsync(Path.Combine(root, key), bytes, token);
    }

    public Task<byte[]> ReadAsync(string key, CancellationToken token)
        => File.ReadAllBytesAsync(Path.Combine(root, key), token);

    public Task DeleteAsync(string key, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        File.Delete(Path.Combine(root, key));
        return Task.CompletedTask;
    }
}

public sealed class R2MediaStore : IMediaStore, IDisposable
{
    private readonly AmazonS3Client client;
    private readonly string bucket;

    public R2MediaStore(IConfiguration configuration)
    {
        string Required(string key) => configuration["R2:" + key] is { Length: > 0 } value
            ? value : throw new InvalidOperationException($"Missing R2:{key}.");
        var account = Required("AccountId");
        if (account.Length != 32 || !account.All(char.IsAsciiHexDigit))
            throw new InvalidOperationException("Invalid R2 AccountId.");
        bucket = Required("Bucket");
        client = new AmazonS3Client(new BasicAWSCredentials(Required("AccessKeyId"), Required("SecretAccessKey")),
            new AmazonS3Config
            {
                ServiceURL = $"https://{account}.r2.cloudflarestorage.com", AuthenticationRegion = "auto",
                ForcePathStyle = true, RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
            });
    }

    public async Task PutAsync(string key, byte[] bytes, CancellationToken token)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        await client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket, Key = key, InputStream = stream, ContentType = QuizMedia.ContentType(bytes),
            DisablePayloadSigning = true, UseChunkEncoding = false
        }, token);
    }

    public async Task<byte[]> ReadAsync(string key, CancellationToken token)
    {
        using var response = await client.GetObjectAsync(bucket, key, token);
        return await ReadImageAsync(response.ResponseStream, response.ContentLength, token);
    }

    internal static async Task<byte[]> ReadImageAsync(Stream stream, long length, CancellationToken token)
    {
        // Allow larger legacy objects, but bound allocation before reading.
        if (length is <= 0 or > 16 * 1024 * 1024) throw new IOException("Invalid stored image length.");
        var bytes = new byte[(int)length];
        await stream.ReadExactlyAsync(bytes, token);
        return bytes;
    }

    public async Task DeleteAsync(string key, CancellationToken token)
        => await client.DeleteObjectAsync(bucket, key, token);

    public void Dispose() => client.Dispose();
}

internal static class QuizImageEncoder
{
    public static byte[] Encode(Stream input, bool lossless)
    {
        var inputBytes = input.CanSeek ? input.Length - input.Position : long.MaxValue;
        using var codec = SKCodec.Create(input);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png
                or SKEncodedImageFormat.Webp) || codec.FrameCount > 1)
            throw EditorException.Invalid("Use a static PNG, JPEG or WebP image.");
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > QuizLimits.ImagePixels ||
            info.Width > QuizLimits.InputSide || info.Height > QuizLimits.InputSide)
            throw EditorException.Invalid("Image dimensions exceed the limit.");
        var scale = Math.Min(1d, (double)QuizLimits.OutputSide / Math.Max(info.Width, info.Height));
        if (lossless && scale < 1) throw LosslessLimit();
        var width = Math.Max(1, (int)(info.Width * scale));
        var height = Math.Max(1, (int)(info.Height * scale));
        // JPEG supports subsampled decoding. Keep enough pixels for the final resize.
        var size = info.Size;
        if (scale < 1 && codec.EncodedFormat == SKEncodedImageFormat.Jpeg)
        {
            var scaled = codec.GetScaledDimensions((float)(Math.Ceiling(scale * 8) / 8));
            if (scaled.Width >= width && scaled.Height >= height && scaled.Width <= info.Width && scaled.Height <= info.Height)
                size = scaled;
        }
        // Preserve the original colors of semi-transparent pixels when no resampling is required.
        var alpha = info.IsOpaque ? SKAlphaType.Opaque : scale < 1 ? SKAlphaType.Premul : SKAlphaType.Unpremul;
        using var bitmap = new SKBitmap(size.Width, size.Height, SKColorType.Rgba8888, alpha);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw EditorException.Invalid("Could not decode image.");

        // Bound the number of encodes and always resample from the original bitmap.
        foreach (var quality in new[] { QuizLimits.WebpQuality, 70, 65, 60 })
        {
            var resize = size.Width != width || size.Height != height;
            using var resized = !resize ? null : bitmap.Resize(
                new SKImageInfo(width, height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            if (resize && resized == null)
                throw EditorException.Invalid("Could not resize image.");
            var frame = resized ?? bitmap;
            if (quality == QuizLimits.WebpQuality)
            {
                var exact = TryLossless(frame, codec.EncodedFormat, inputBytes, lossless);
                if (exact != null) return exact;
                if (lossless) throw LosslessLimit();
            }
            using var encoded = frame.Encode(SKEncodedImageFormat.Webp, quality)
                ?? throw EditorException.Invalid("Could not encode image.");
            if (encoded.Size <= QuizLimits.ImageBytes) return encoded.ToArray();
            var factor = Math.Clamp(Math.Sqrt((double)QuizLimits.ImageBytes / encoded.Size) * 0.95, 0.5, 0.9);
            width = Math.Max(1, (int)(width * factor));
            height = Math.Max(1, (int)(height * factor));
        }
        throw new EditorException(400, "Image too large.", new()
        {
            ["file"] = [$"Зменште зображення. Після обробки воно перевищує {QuizLimits.ImageBytes / 1024} КіБ."]
        });
    }

    private static byte[]? TryLossless(SKBitmap frame, SKEncodedImageFormat source, long inputBytes, bool strict)
    {
        // A dense PNG already using over two bytes per target pixel is expensive to retry
        // losslessly. In automatic mode keep the bounded photo path for these large uploads.
        if (!strict && source == SKEncodedImageFormat.Png && inputBytes > QuizLimits.ImageBytes &&
            inputBytes >= 2L * frame.Width * frame.Height) return null;

        // For lossless WebP the quality parameter controls compression effort, not fidelity.
        using var pixels = frame.PeekPixels();
        using var webp = pixels.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 60))
            ?? throw EditorException.Invalid("Could not encode image.");
        // A sanitized PNG can be much smaller for diagrams with transparency.
        if (source == SKEncodedImageFormat.Png && webp.Size > 1024 && (strict || inputBytes <= QuizLimits.ImageBytes))
        {
            using var png = pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 9));
            if (png != null && png.Size < webp.Size && png.Size <= QuizLimits.ImageBytes)
                return png.ToArray();
        }
        return webp.Size <= QuizLimits.ImageBytes && (strict || webp.Size <= inputBytes) ? webp.ToArray() : null;
    }

    private static EditorException LosslessLimit() => new(400, "Lossless image exceeds limits.", new()
    {
        ["file"] = [$"Без втрати якості зображення має вміститися у {QuizLimits.ImageBytes / 1024} КіБ і {QuizLimits.OutputSide} пікселів на сторону."]
    });
}
