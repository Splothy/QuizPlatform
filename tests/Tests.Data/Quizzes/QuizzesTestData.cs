using Domain.Categories;
using Domain.Quizzes;

namespace Tests.Data.Quizzes;

public static class QuizzesTestData
{
    public static Quiz Create(string title, string description, QuizSettings settings, params CategoryId[] categoryIds)
    {
        var quiz = Quiz.New(QuizId.New(), title, description, settings);
        foreach (var categoryId in categoryIds)
        {
            quiz.AddCategory(categoryId);
        }

        return quiz;
    }
}
