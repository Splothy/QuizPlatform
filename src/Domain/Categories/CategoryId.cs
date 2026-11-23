namespace Domain.Categories;

public record CategoryId(Guid Value)
{
    public static CategoryId New() => new CategoryId(Guid.NewGuid());
    public static CategoryId Empty() => new CategoryId(Guid.Empty);

    public override string ToString()
    {
        return Value.ToString();
    }
}
