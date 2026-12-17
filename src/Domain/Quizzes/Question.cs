namespace Domain.Quizzes;

public class Question
{
    public QuestionId Id { get; private set; }
    public QuizId QuizId { get; private set; }
    public Quiz? Quiz { get; private set; }
    public string Text { get; private set; }
    public int Position { get; private set; }
    public ICollection<Answer> Answers { get; private set; } = [];

    private Question(QuestionId id, QuizId quizId, string text, int position)
    {
        Id = id;
        QuizId = quizId;
        Text = text;
        Position = position;
    }

    public static Question New(QuestionId id, QuizId quizId, string text, int position)
        => new(id, quizId, text, position);

    public void AddAnswer(string text, bool isCorrect)
        => Answers.Add(Answer.New(AnswerId.New(), Id, text, Answers.Count, isCorrect));
}
