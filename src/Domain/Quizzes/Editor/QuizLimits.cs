namespace Domain.Quizzes.Editor;

public static class QuizLimits
{
    public const int Title = 150;
    public const int Description = 500;
    public const int Question = 1_000;
    public const int Choice = 300;
    public const int TextAnswer = 512;
    public const int ImageAlt = 250;
    public const int PlayerName = 30;
    public const int DocumentBytes = 512 * 1024;
    public const int DraftRequestBytes = 2 * 1024 * 1024;
    public const int AnswerRequestBytes = 16 * 1024;
    public const int UploadBytes = 8 * 1024 * 1024;
    public const int ImageRequestBytes = UploadBytes + 1024 * 1024;
    public const int ImageBytes = 500 * 1024;
    public const int ImagePixels = 12_000_000;
    public const int InputSide = 8192;
    public const int OutputSide = 1600;
    public const int WebpQuality = 80;
}
