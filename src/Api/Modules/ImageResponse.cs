using Application.Quizzes.Editor;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Api.Modules;

internal static class ImageResponse
{
    internal const string Revalidate = "private, no-cache, must-revalidate";

    public static async Task<IActionResult> ServeAsync(this ControllerBase controller, AuthorizedImage image,
        CancellationToken token)
    {
        // Asset IDs are immutable. Do not expose storage keys or fingerprints shared by copies.
        var tag = new EntityTagHeaderValue($"\"{image.Id:N}\"");
        var matches = controller.Request.GetTypedHeaders().IfNoneMatch?
            .Any(value => value.Equals(EntityTagHeaderValue.Any) || value.Compare(tag, useStrongComparison: false)) == true;
        var bytes = matches ? null : await image.ReadAsync(token);
        var headers = controller.Response.Headers;
        headers.ETag = tag.ToString();
        headers.CacheControl = Revalidate;
        headers.AppendCommaSeparatedValues(HeaderNames.Vary, HeaderNames.Cookie);
        return bytes == null
            ? controller.StatusCode(StatusCodes.Status304NotModified)
            : controller.File(bytes, QuizMedia.ContentType(bytes));
    }
}
