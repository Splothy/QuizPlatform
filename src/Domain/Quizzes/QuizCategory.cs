using Domain.Categories;

namespace Domain.Quizzes;

public class QuizCategory
{
    public QuizId QuizId { get; private set; }
    public CategoryId CategoryId { get; private set; }
    public Quiz? Quiz { get; private set; }
    public Category? Category { get; private set; }

    private QuizCategory(QuizId quizId, CategoryId categoryId)
    {
        QuizId = quizId;
        CategoryId = categoryId;
    }
    
    public static QuizCategory New(QuizId quizId, CategoryId categoryId)
        => new(quizId, categoryId);
}
