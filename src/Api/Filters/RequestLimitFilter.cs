using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Api.Filters;

// RequestSizeLimit configures the server. Check the declared size before MVC reads the model
// and cover hosts without a request-size feature when the client streams a JSON body.
public sealed class RequestLimitFilter : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        var request = http.Request;
        if (http.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize is long limit)
        {
            if (request.ContentLength > limit || request.ContentLength == null &&
                http.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize == null &&
                await ExceedsAsync(request, limit, http.RequestAborted))
            {
                context.Result = new StatusCodeResult(StatusCodes.Status413PayloadTooLarge);
                return;
            }
        }
        await next();
    }

    private static async Task<bool> ExceedsAsync(HttpRequest request, long limit, CancellationToken token)
    {
        request.EnableBuffering();
        var stream = request.Body;
        var buffer = new byte[8192];
        while (stream.Position <= limit)
        {
            var length = (int)Math.Min(buffer.Length, limit - stream.Position + 1);
            if (await stream.ReadAsync(buffer.AsMemory(0, length), token) != 0) continue;
            stream.Position = 0;
            return false;
        }
        return true;
    }
}
