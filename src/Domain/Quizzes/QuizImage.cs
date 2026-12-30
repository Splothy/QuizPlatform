namespace Domain.Quizzes;

public class QuizImage
{
    public QuizImageId Id { get; private set; }
    public string OriginalName { get; private set; }
    public long SizeBytes { get; private set; }
    public QuizId QuizId { get; private set; }
    public Quiz? Quiz { get; private set; }

    private QuizImage(QuizImageId id, string originalName, QuizId quizId)
    {
        Id = id;
        OriginalName = originalName;
        QuizId = quizId;
    }

    public static QuizImage New(QuizImageId id, string originalName, QuizId quizId)
        => new(id, originalName, quizId);

    public void SetSize(long bytes) => SizeBytes = bytes;

    public void ReplaceFile(string originalName) => OriginalName = originalName;
}
