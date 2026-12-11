using Application.Categories.Exceptions;
using Microsoft.AspNetCore.Mvc;

namespace Api.Modules.Errors;

public static class CategoryErrorFactory
{
    public static ObjectResult ToObjectResult(this CategoryException error, ILogger logger)
    {
        var (status, title) = error switch
        {
            CategoryAlreadyExistsException => (StatusCodes.Status409Conflict, "Category already exists"),
            CategoryInUseException => (StatusCodes.Status409Conflict, "Category is in use"),
            CategoryNotFoundException => (StatusCodes.Status404NotFound, "Category not found"),
            _ => (StatusCodes.Status500InternalServerError, "Category operation failed")
        };

        if (status == StatusCodes.Status500InternalServerError)
        {
            logger.LogError(error, "Category operation failed.");
        }

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = status == StatusCodes.Status500InternalServerError ? null : error.Message
        };

        return new ObjectResult(problem) { StatusCode = status };
    }
}
