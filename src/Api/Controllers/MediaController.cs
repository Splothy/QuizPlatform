using Api.Modules;
using Application.Administration;
using Application.Quizzes.Editor;
using Domain.Accounts;
using Domain.Quizzes.Editor;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Authorize]
[Route("api/media")]
public sealed class MediaController(IMediaLibrary library, ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] ListOptions options, CancellationToken token)
        => Ok(await library.ListAsync(options, token));

    [HttpPost, RequestSizeLimit(QuizLimits.ImageRequestBytes)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken token, [FromQuery] bool lossless = true)
    {
        if (file.Length is < 1 or > QuizLimits.UploadBytes) throw EditorException.Invalid("Upload at most 8 MiB.");
        await using var stream = file.OpenReadStream();
        var id = await sender.Send(new UploadMedia(stream, lossless), token);
        return CreatedAtAction(nameof(Read), new { id }, new { id });
    }

    [HttpPost("import/{imageId:guid}")]
    public async Task<IActionResult> Import(Guid imageId, CancellationToken token, [FromQuery] bool lossless = true)
    {
        var id = await sender.Send(new ImportMedia(imageId, lossless), token);
        return Ok(new { id });
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, QuizMedia.Webp, QuizMedia.Png)]
    public async Task<IActionResult> Read(Guid id, CancellationToken token)
    {
        var image = await library.OpenAsync(id, null, token);
        var bytes = await image.ReadAsync(token);
        return File(bytes, QuizMedia.ContentType(bytes));
    }

    [AllowAnonymous, HttpGet("/api/quizzes/{quizId:guid}/media/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, QuizMedia.Webp, QuizMedia.Png)]
    public async Task<IActionResult> Published(Guid quizId, Guid id, CancellationToken token)
    {
        var image = await library.OpenAsync(id, quizId, token, User.HasClaim("FullSession", "true"));
        return await this.ServeAsync(image, token);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken token)
    {
        await sender.Send(new CleanMedia(id), token);
        return NoContent();
    }

    [HttpPost("cleanup")]
    public async Task<IActionResult> Cleanup(CancellationToken token)
        => Ok(new { deleted = await sender.Send(new CleanMedia(null), token) });

    [Authorize(Roles = AccountRoles.Administrators), HttpGet("/api/admin/storage")]
    public async Task<IActionResult> Usage(CancellationToken token) => Ok(await library.UsageAsync(token));
}
