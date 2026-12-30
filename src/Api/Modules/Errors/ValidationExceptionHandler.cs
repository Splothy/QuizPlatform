using Application.Quizzes.Editor;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Api.Modules.Errors;

public sealed class ValidationExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var modelState = new ModelStateDictionary();
        switch (exception)
        {
            case ValidationException validation:
                foreach (var failure in validation.Errors)
                    modelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
                break;
            case EditorException { Status: 400, Errors: { } errors }:
                foreach (var (field, messages) in errors)
                    foreach (var message in messages)
                        modelState.AddModelError(field, message);
                break;
            default:
                return false;
        }

        var factory = httpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateValidationProblemDetails(
            httpContext, modelState, statusCode: StatusCodes.Status400BadRequest);

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        await httpContext.Response.WriteAsJsonAsync(
            problem, options: null, contentType: "application/problem+json", cancellationToken: cancellationToken);
        return true;
    }
}
