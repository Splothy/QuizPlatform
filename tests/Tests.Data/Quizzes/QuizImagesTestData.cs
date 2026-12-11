using Domain.Quizzes;

namespace Tests.Data.Quizzes;

public static class QuizImagesTestData
{
    public static QuizImage Create(QuizId quizId, string originalName)
        => QuizImage.New(QuizImageId.New(), originalName, quizId);
}
