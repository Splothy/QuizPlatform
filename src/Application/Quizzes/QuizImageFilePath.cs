using Domain.Quizzes;

namespace Application.Quizzes;

internal static class QuizImageFilePath
{
    public static string For(QuizImage image) => $"{image.QuizId}/{image.Id}{Extension(image.OriginalName)}";

    public static bool HasSafeExtension(string originalName)
        => Extension(originalName).Skip(1).All(char.IsAsciiLetterOrDigit);

    private static string Extension(string originalName) => Path.GetExtension(originalName.Replace('\\', '/'));
}
