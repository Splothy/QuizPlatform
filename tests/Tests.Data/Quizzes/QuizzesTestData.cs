using Domain.Categories;
using Domain.Quizzes;

namespace Tests.Data.Quizzes;

public static class QuizzesTestData
{
    public static Quiz Create(string title, string description, QuizSettings settings, params CategoryId[] categoryIds)
    {
        var quiz = Quiz.New(QuizId.New(), title, description, settings,
            new Guid("84e333a8-8abc-4701-a611-9a93ac925dd4"));
        foreach (var categoryId in categoryIds)
        {
            quiz.AddCategory(categoryId);
        }

        return quiz;
    }
}
