namespace Domain.Quizzes;

public record QuizImageId(Guid Value)
{
    public static QuizImageId New() => new QuizImageId(Guid.NewGuid());
    public static QuizImageId Empty() => new QuizImageId(Guid.Empty);

    public override string ToString()
    {
        return Value.ToString();
    }
}
