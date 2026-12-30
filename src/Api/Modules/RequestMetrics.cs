using System.Diagnostics;
using Infrastructure.Administration;

namespace Api.Modules;

internal sealed class RequestMetrics(RequestDelegate next, TechnicalCounters counters)
{
    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(static state =>
        {
            var response = (HttpResponse)state;
            var headers = response.Headers;
            if (response.StatusCode is not (StatusCodes.Status200OK or StatusCodes.Status304NotModified)
                || headers.CacheControl != ImageResponse.Revalidate)
                headers.CacheControl = "private, no-store";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Content-Type-Options"] = "nosniff";
            return Task.CompletedTask;
        }, context.Response);

        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api") && !path.StartsWithSegments("/quizzes") &&
            !path.StartsWithSegments("/categories"))
        {
            await next(context);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        var status = StatusCodes.Status500InternalServerError;
        try
        {
            await next(context);
            status = context.Response.StatusCode;
        }
        finally
        {
            if (!context.RequestAborted.IsCancellationRequested)
                counters.Request(status, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}
