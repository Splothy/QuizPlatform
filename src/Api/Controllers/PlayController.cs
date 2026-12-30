using Api.Modules;
using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Application.Quizzes.Live;
using Domain.Quizzes.Play;
using Domain.Quizzes.Editor;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Controllers;

[Route("api")]
[ApiController]
public sealed class PlayController(IPlayEntry entry, ISender sender, PlayerIdentity identity,
    IMediaLibrary media) : ControllerBase
{
    public sealed record Grant(int Count);
    public sealed record ClosePoll(DateTimeOffset? ClosesAt = null);
    public sealed record FinishInput(bool Confirm = false);

    // Resolve omitted fields only at the HTTP boundary. Persisted runs always have concrete rules.
    public sealed record RuleInput(int? Limit = 1, bool Free = false, bool? Game = null, string? Reveal = null,
        bool ShowCounts = true, bool ShowPlace = true, bool ShowBoard = true, bool ShowStatistics = false,
        bool AllowGuests = true, bool AllowFinish = false, int GraceMinutes = 60, RunOverrides? Overrides = null)
    {
        public PlayRules Resolve(bool live) => new(Limit, Free, Game ?? live,
            Reveal ?? (live ? "question" : "finish"), ShowCounts, ShowPlace, ShowBoard, ShowStatistics,
            AllowGuests, AllowFinish, GraceMinutes, Overrides);
    }

    public sealed record CatalogRules(PlayRules? Rules);
    public sealed record RunInput(RuleInput? Rules = null, DateTimeOffset? ClosesAt = null, LiveOptions? Live = null,
        Guid? VersionId = null);

    [HttpPost("quizzes/{id:guid}/runs")]
    public async Task<IActionResult> Create(Guid id, RunInput input, bool check, CancellationToken token)
    {
        var command = new CreateRun(input.Rules?.Resolve(input.Live != null), input.ClosesAt, input.Live, input.VersionId);
        var host = input.Live == null ? null : identity.Get(HttpContext, true);
        return Ok(await sender.Send(new ConfigureRun(id, command, false, check, host), token));
    }

    [HttpPut("quizzes/{id:guid}/rules")]
    public async Task<IActionResult> Configure(Guid id, CatalogRules input, bool check, CancellationToken token)
        => Ok(await sender.Send(new ConfigureRun(id, new CreateRun(input.Rules), true, check), token));

    [HttpPost("quizzes/{id:guid}/polls/{questionId:guid}/close")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Schedule(Guid id, Guid questionId, ClosePoll input, CancellationToken token)
    {
        await sender.Send(new SchedulePoll(id, questionId, input.ClosesAt), token);
        return NoContent();
    }

    [HttpGet("runs/{id:guid}/state")]
    public async Task<IActionResult> State(Guid id, CancellationToken token)
        => Ok(await sender.Send(new ManageRun(id, RunAction.State), token));

    [HttpPost("runs/{id:guid}/rotate-invitation")]
    public async Task<IActionResult> Rotate(Guid id, CancellationToken token)
        => Ok(await sender.Send(new ManageRun(id, RunAction.Rotate), token));

    [HttpPost("runs/{id:guid}/close")]
    public async Task<IActionResult> Close(Guid id, CancellationToken token)
        => Ok(await sender.Send(new ManageRun(id, RunAction.Close), token));

    [Authorize(Roles = Domain.Accounts.AccountRoles.Administrators), HttpPost("admin/runs/{id:guid}/stop")]
    public async Task<IActionResult> Stop(Guid id, CancellationToken token)
        => Ok(await sender.Send(new ManageRun(id, RunAction.Stop, identity.Get(HttpContext)), token));

    [HttpPost("runs/{id:guid}/participants/{participant:guid}/extra-attempts")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Extra(Guid id, Guid participant, Grant input, CancellationToken token)
    {
        await sender.Send(new GrantAttempts(id, participant, input.Count), token);
        return NoContent();
    }

    [AllowAnonymous, HttpGet("quizzes/{id:guid}/rules")]
    public async Task<IActionResult> Rules(Guid id, CancellationToken token)
        => Ok(await entry.RulesAsync(identity.Get(HttpContext, true), id, null, token));

    [AllowAnonymous, EnableRateLimiting("join"), HttpPost("runs/join")]
    public async Task<IActionResult> Join(JoinRun input, CancellationToken token)
    {
        var player = identity.Get(HttpContext, true);
        return Ok(await sender.Send(new JoinInvitation(player, input), token));
    }

    [AllowAnonymous, HttpPost("quizzes/{id:guid}/attempts")]
    public async Task<IActionResult> Start(Guid id, StartInput input, CancellationToken token)
        => Ok(await sender.Send(new StartAttempt(id, true, identity.Get(HttpContext), input), token));

    [AllowAnonymous, HttpPost("runs/{id:guid}/attempts")]
    public async Task<IActionResult> StartRun(Guid id, StartInput input, CancellationToken token)
        => Ok(await sender.Send(new StartAttempt(id, false, identity.Get(HttpContext), input), token));

    private PlayAction Command(Guid id, ActionKind kind, Guid? target = null, AnswerInput? answer = null, bool confirm = false)
    {
        if (!Guid.TryParse(Request.Headers["X-Quiz-Tab"], out var tab) ||
            !long.TryParse(Request.Headers["X-Quiz-Epoch"], out var epoch))
            throw EditorException.Invalid("Supply X-Quiz-Tab and X-Quiz-Epoch.");
        return new PlayAction(id, identity.Get(HttpContext), new Tab(tab, epoch), kind, target, answer, confirm);
    }

    [AllowAnonymous, HttpGet("attempts/{id:guid}/current")]
    public async Task<IActionResult> Current(Guid id, CancellationToken token)
        => Ok(await sender.Send(Command(id, ActionKind.Current), token));

    [AllowAnonymous, HttpGet("attempts/{id:guid}/questions/{questionId:guid}")]
    public async Task<IActionResult> Question(Guid id, Guid questionId, CancellationToken token)
        => Ok(await sender.Send(Command(id, ActionKind.Navigate, questionId), token));

    [AllowAnonymous, HttpPost("attempts/{id:guid}/heartbeat")]
    public async Task<IActionResult> Heartbeat(Guid id, CancellationToken token)
        => Ok(await sender.Send(Command(id, ActionKind.Heartbeat), token));

    [AllowAnonymous, HttpPost("attempts/{id:guid}/take-over")]
    public async Task<IActionResult> Transfer(Guid id, CancellationToken token)
        => Ok(await sender.Send(Command(id, ActionKind.TakeOver), token));

    [AllowAnonymous, HttpPost("attempts/{id:guid}/answers"), RequestSizeLimit(QuizLimits.AnswerRequestBytes)]
    public async Task<IActionResult> Answer(Guid id, AnswerInput input, CancellationToken token)
        => Ok(await sender.Send(Command(id, ActionKind.Answer, answer: input), token));

    [AllowAnonymous, HttpPost("attempts/{id:guid}/finish")]
    public async Task<IActionResult> Finish(Guid id, FinishInput input, CancellationToken token)
        => Ok(await sender.Send(Command(id, ActionKind.Finish, confirm: input.Confirm), token));

    [AllowAnonymous, HttpGet("attempts/{id:guid}/media/{file:guid}")]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, QuizMedia.Webp, QuizMedia.Png)]
    public async Task<IActionResult> Image(Guid id, Guid file, CancellationToken token)
    {
        var version = (Guid)await sender.Send(Command(id, ActionKind.Media, file), token);
        var image = await media.OpenForVersionAsync(file, version, token);
        return await this.ServeAsync(image, token);
    }
}
