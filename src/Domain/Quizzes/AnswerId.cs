namespace Domain.Quizzes;

public record AnswerId(Guid Value)
{
    public static AnswerId New() => new AnswerId(Guid.NewGuid());
    public static AnswerId Empty() => new AnswerId(Guid.Empty);

    public override string ToString()
    {
        return Value.ToString();
    }
}
