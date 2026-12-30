using Application.Administration;
using Application.Common.Interfaces.Services;
using Application.Quizzes.Editor;
using Domain.Quizzes.Editor;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Authorize]
[Route("api/quizzes")]
public sealed class EditorController(ISender sender, ILibraryQueries queries,
    ICurrentAccount account) : ControllerBase
{
    public sealed record SaveInput(long Revision, QuizDocument Document);
    public sealed record PublishInput(long Revision, string Visibility = "private", bool AllowCopy = false,
        bool ConfirmPublic = false);
    public sealed record CopyInput(Guid VersionId, Guid[] QuestionIds);
    public sealed record CheckInput(long Revision, Guid QuestionId, ResponseInput Answer, long ElapsedMs, bool Game);

    [HttpPost, RequestSizeLimit(QuizLimits.DraftRequestBytes)]
    [ProducesResponseType<DraftResult>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(QuizDocument document, CancellationToken token)
    {
        var draft = await sender.Send(new SaveDraft(null, 0, document), token);
        return CreatedAtAction(nameof(Draft), new { id = draft.Id }, draft);
    }

    [HttpGet("{id:guid}/draft")]
    [ProducesResponseType<DraftResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Draft(Guid id, CancellationToken token)
        => Ok(await queries.DraftAsync(id, token));

    [HttpPut("{id:guid}/draft"), RequestSizeLimit(QuizLimits.DraftRequestBytes)]
    [ProducesResponseType<DraftResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Save(Guid id, SaveInput input, CancellationToken token)
        => Ok(await sender.Send(new SaveDraft(id, input.Revision, input.Document), token));

    [HttpPost("{id:guid}/publish")]
    [ProducesResponseType<PublishedResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Publish(Guid id, PublishInput input, CancellationToken token)
        => Ok(await sender.Send(new PublishDraft(id, input.Revision, input.Visibility,
            input.AllowCopy, input.ConfirmPublic), token));

    [HttpGet("{id:guid}/versions")]
    public async Task<IActionResult> Versions(Guid id, CancellationToken token)
        => Ok(await queries.VersionsAsync(id, token));

    [HttpGet("{id:guid}/preview")]
    public async Task<IActionResult> Inspect(Guid id, Guid? questionId, CancellationToken token)
        => Ok(Preview.Build(await queries.DraftAsync(id, token), questionId));

    [HttpPost("{id:guid}/preview/answer"), RequestSizeLimit(QuizLimits.AnswerRequestBytes)]
    public async Task<IActionResult> Check(Guid id, CheckInput input, CancellationToken token)
        => Ok(Preview.Score(await queries.DraftAsync(id, token), input.Revision, input.QuestionId,
            input.Answer, input.ElapsedMs, input.Game));

    [HttpGet("{id:guid}/duplicate-preview")]
    public async Task<IActionResult> DuplicatePreview(Guid id, CancellationToken token)
        => Ok(await queries.DuplicatePreviewAsync(id, token));

    [HttpPost("{id:guid}/duplicate"), RequestSizeLimit(QuizLimits.DraftRequestBytes)]
    [ProducesResponseType<DraftResult>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Duplicate(Guid id, CopyInput input, CancellationToken token)
    {
        var draft = await sender.Send(new DuplicateQuiz(id, input.VersionId, input.QuestionIds), token);
        return CreatedAtAction(nameof(Draft), new { id = draft.Id }, draft);
    }

    [HttpGet("mine")]
    public async Task<IActionResult> Mine([FromQuery] ListOptions options, bool deleted, Guid? quizId, CancellationToken token)
        => Ok(await queries.MineAsync(options, deleted, quizId, token));

    [HttpPut("{id:guid}/bookmark")]
    [HttpDelete("{id:guid}/bookmark")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Bookmark(Guid id, CancellationToken token)
    {
        await sender.Send(new SetBookmark(id, HttpMethods.IsPut(Request.Method)), token);
        return NoContent();
    }

    [AllowAnonymous, HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Catalog([FromQuery] ListOptions options, [FromQuery] Guid[] categoryId,
        int? minMinutes, int? maxMinutes, bool untimed, bool saved, [FromQuery] Guid[] quizId, CancellationToken token)
        => Ok(await queries.CatalogAsync(options, categoryId, minMinutes, maxMinutes, untimed,
            User.HasClaim("FullSession", "true") ? account.Id : null, saved, quizId, token));

    [AllowAnonymous, HttpGet("{id:guid}"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Card(Guid id, CancellationToken token)
        => Ok(await queries.PageAsync(id, User.HasClaim("FullSession", "true") ? account.Id : null, token));

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken token)
    {
        await sender.Send(new TrashQuiz(id), token);
        return NoContent();
    }

    [HttpPost("{id:guid}/restore")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Restore(Guid id, CancellationToken token)
    {
        await sender.Send(new RestoreQuiz(id), token);
        return NoContent();
    }

    [HttpDelete("{id:guid}/permanent")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Purge(Guid id, CancellationToken token)
    {
        await sender.Send(new PurgeQuiz(id), token);
        return NoContent();
    }
}
