using Domain.Categories;
using Domain.Quizzes;

namespace Application.Quizzes.Exceptions;

public abstract class QuizException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class QuizAlreadyExistsException(string title)
    : QuizException($"A quiz titled '{title}' already exists.");

public sealed class QuizNotFoundException(QuizId id)
    : QuizException($"Quiz '{id}' was not found.");

public sealed class QuizImageNotFoundException(QuizId quizId, QuizImageId imageId)
    : QuizException($"Image '{imageId}' was not found for quiz '{quizId}'.");

public sealed class QuizCategoriesNotFoundException(IReadOnlyList<CategoryId> missingCategoryIds)
    : QuizException("One or more requested categories were not found.")
{
    public IReadOnlyList<CategoryId> MissingCategoryIds { get; } = missingCategoryIds;
}

public sealed class QuizUnhandledException(Exception innerException)
    : QuizException("An unexpected error occurred while processing the quiz.", innerException);

public sealed class QuizLimitException(string message) : QuizException(message);
