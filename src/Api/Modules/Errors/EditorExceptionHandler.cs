using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Modules.Errors;

public sealed class EditorExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken token)
    {
        if (context.Request.Path.StartsWithSegments("/api/runs") && DatabaseAvailability.TemporaryFailure(exception))
        {
            context.Response.Headers.RetryAfter = "3";
            await Results.Problem(statusCode: 503, title: "Game storage unavailable. Refresh state before retrying.")
                .ExecuteAsync(context);
            return true;
        }
        var problem = exception switch
        {
            AttemptTabConflict tab => Results.Problem(statusCode: 409, title: tab.Message,
                extensions: new Dictionary<string, object?> { ["epoch"] = tab.Epoch }),
            BadHttpRequestException { StatusCode: 413 } => Results.Problem(statusCode: 413, title: "Request too large."),
            EditorException error => Results.Problem(statusCode: error.Status, title: error.Message),
            DbUpdateConcurrencyException => Results.Problem(statusCode: 409, title: "Record changed. Reload it."),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation
                or PostgresErrorCodes.ForeignKeyViolation } } => Results.Problem(statusCode: 409, title: "Record conflict."),
            _ => null
        };
        if (problem == null) return false;
        await problem.ExecuteAsync(context);
        return true;
    }
}
