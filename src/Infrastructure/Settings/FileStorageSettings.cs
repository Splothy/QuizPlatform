namespace Infrastructure.Settings;

public sealed class FileStorageSettings
{
    public const string SectionName = "FileStorage";

    public string RootPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "quiz-images");
}
