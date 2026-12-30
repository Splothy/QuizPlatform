using Application.Quizzes.Exceptions;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Errors;

public static class QuizErrorFactory
{
    public static ObjectResult ToObjectResult(this QuizException error, ILogger logger)
    {
        var (status, title) = error switch
        {
            QuizLimitException => (StatusCodes.Status409Conflict, "Quiz limit reached"),
            QuizAlreadyExistsException => (StatusCodes.Status409Conflict, "Quiz already exists"),
            QuizNotFoundException => (StatusCodes.Status404NotFound, "Quiz not found"),
            QuizImageNotFoundException => (StatusCodes.Status404NotFound, "Quiz image not found"),
            QuizCategoriesNotFoundException => (StatusCodes.Status404NotFound, "Categories not found"),
            _ => (StatusCodes.Status500InternalServerError, "Quiz operation failed")
        };

        if (status == StatusCodes.Status500InternalServerError)
        {
            logger.LogError(error, "Quiz operation failed.");
        }

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = status == StatusCodes.Status500InternalServerError ? null : error.Message
        };

        if (error is QuizCategoriesNotFoundException missing)
        {
            problem.Extensions["missingCategoryIds"] = missing.MissingCategoryIds.Select(id => id.Value).ToArray();
        }

        return new ObjectResult(problem) { StatusCode = status };
    }
}
