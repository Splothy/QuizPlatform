namespace Domain.Quizzes;

public record QuizId(Guid Value)
{
    public static QuizId New() => new QuizId(Guid.NewGuid());
    public static QuizId Empty() => new QuizId(Guid.Empty);

    public override string ToString()
    {
        return Value.ToString();
    }
}
