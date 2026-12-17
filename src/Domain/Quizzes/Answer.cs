namespace Domain.Quizzes;

public class Answer
{
    public AnswerId Id { get; private set; }
    public QuestionId QuestionId { get; private set; }
    public Question? Question { get; private set; }
    public string Text { get; private set; }
    public int Position { get; private set; }
    public bool IsCorrect { get; private set; }

    private Answer(AnswerId id, QuestionId questionId, string text, int position, bool isCorrect)
    {
        Id = id;
        QuestionId = questionId;
        Text = text;
        Position = position;
        IsCorrect = isCorrect;
    }

    public static Answer New(AnswerId id, QuestionId questionId, string text, int position, bool isCorrect)
        => new(id, questionId, text, position, isCorrect);
}
