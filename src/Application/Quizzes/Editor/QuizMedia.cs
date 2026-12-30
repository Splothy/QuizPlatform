namespace Application.Quizzes.Editor;

// Only server-encoded WebP and PNG are stored in the media library.
public static class QuizMedia
{
    public const string Webp = "image/webp";
    public const string Png = "image/png";

    public static string ContentType(ReadOnlySpan<byte> data)
        => data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]) ? Png : Webp;
}
