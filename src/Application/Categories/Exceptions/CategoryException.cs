using Domain.Categories;

namespace Application.Categories.Exceptions;

public abstract class CategoryException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class CategoryAlreadyExistsException(string name)
    : CategoryException($"A category named '{name}' already exists.");

public sealed class CategoryNotFoundException(CategoryId id)
    : CategoryException($"Category '{id}' was not found.");

public sealed class CategoryInUseException(CategoryId id)
    : CategoryException($"Category '{id}' is assigned to one or more quizzes.");

public sealed class CategoryUnhandledException(Exception innerException)
    : CategoryException("An unexpected error occurred while processing the category.", innerException);
