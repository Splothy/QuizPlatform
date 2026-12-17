namespace Domain.Quizzes;

public record QuestionId(Guid Value)
{
    public static QuestionId New() => new QuestionId(Guid.NewGuid());
    public static QuestionId Empty() => new QuestionId(Guid.Empty);

    public override string ToString()
    {
        return Value.ToString();
    }
}
