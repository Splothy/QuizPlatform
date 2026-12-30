using Api.Modules;
using Application.Quizzes.Editor;
using Application.Quizzes.Live;
using Application.Quizzes.Play;
using Domain.Quizzes.Editor;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Controllers;

[ApiController, AllowAnonymous, ExistingLiveGame, Route("api/runs/{id:guid}")]
public sealed class LiveController(ISender sender, ILiveGame game, PlayerIdentity identity, LiveTickets tickets,
    AccountCookies account) : ControllerBase
{
    [HttpPost("live-token")]
    public async Task<IActionResult> Token(Guid id, CancellationToken token)
    {
        var who = await game.TicketAsync(id, identity.Get(HttpContext), account.Current?.Session.Id, token);
        return Ok(new { accessToken = tickets.Issue(who), expiresIn = 60 });
    }

    [HttpGet("live"), EnableRateLimiting("live-state")]
    public async Task<IActionResult> ViewState(Guid id, CancellationToken token)
        => Ok(await game.ViewAsync(id, identity.Get(HttpContext), token));

    [HttpGet("players")]
    public async Task<IActionResult> Players(Guid id, CancellationToken token)
        => Ok(await game.ViewAsync(id, identity.Get(HttpContext), token, roster: true));

    [HttpGet("live/media/{assetId:guid}"), EnableRateLimiting("live-media")]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, QuizMedia.Webp, QuizMedia.Png)]
    public async Task<IActionResult> Image(Guid id, Guid assetId, CancellationToken token)
    {
        var image = await game.OpenImageAsync(id, identity.Get(HttpContext), assetId, token);
        return await this.ServeAsync(image, token);
    }

    public sealed record LiveAnswer(long Round, AnswerInput Input);

    [HttpPost("answers"), RequestSizeLimit(QuizLimits.AnswerRequestBytes)]
    public async Task<IActionResult> Answer(Guid id, LiveAnswer request, CancellationToken token)
        => Ok(await sender.Send(new LiveCommand(id, identity.Get(HttpContext), LiveAction.Answer,
            new LiveInput(request.Round, request.Input.QuestionId), request.Input), token));

    [HttpPost("{command:regex(^(start|next|close-question|late-join|remove|block|unblock|rotate)$)}")]
    public async Task<IActionResult> Control(Guid id, string command, LiveInput input, CancellationToken token)
    {
        var action = command switch
        {
            "start" => LiveAction.Start,
            "next" => LiveAction.Next,
            "close-question" => LiveAction.CloseQuestion,
            "late-join" => LiveAction.LateJoin,
            "remove" => LiveAction.Remove,
            "block" => LiveAction.Block,
            "unblock" => LiveAction.Unblock,
            "rotate" => LiveAction.Rotate,
            _ => throw EditorException.Missing()
        };
        return Ok(await sender.Send(new LiveCommand(id, identity.Get(HttpContext), action, input), token));
    }
}
