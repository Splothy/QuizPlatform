using Application.Administration;
using Microsoft.AspNetCore.Diagnostics;

namespace Api.Modules.Errors;

public sealed class AdminExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken token)
    {
        if (exception is not AdminException error) return false;
        await Results.Problem(statusCode: error.Status, title: error.Message).ExecuteAsync(context);
        return true;
    }
}
