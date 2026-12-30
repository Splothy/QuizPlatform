using Application.Quizzes.Play;
using Api.Modules;
using Application.Administration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ResultsController(IPlayReports reports, PlayerIdentity identity) : ControllerBase
{
    [AllowAnonymous, HttpGet("attempts/{id:guid}/result")]
    public async Task<IActionResult> Result(Guid id, CancellationToken token)
        => Ok(await reports.ResultAsync(id, identity.Get(HttpContext), false, token));

    [HttpGet("attempts/{id:guid}/report")]
    public async Task<IActionResult> Report(Guid id, CancellationToken token)
        => Ok(await reports.ResultAsync(id, identity.Get(HttpContext), true, token));

    [HttpGet("quizzes/{id:guid}/statistics")]
    public async Task<IActionResult> Statistics(Guid id, int? variant, Guid? runId,
        [FromQuery] ListOptions options, CancellationToken token)
        => Ok(await reports.StatisticsAsync(id, variant, runId, identity.Get(HttpContext), options, token));

    [HttpGet("quizzes/{id:guid}/runs")]
    public async Task<IActionResult> Runs(Guid id, [FromQuery] ListOptions options, CancellationToken token)
        => Ok(await reports.RunsAsync(id, identity.Get(HttpContext), options, token));

    [HttpGet("runs/{id:guid}/statistics")]
    public async Task<IActionResult> Distribution(Guid id, CancellationToken token)
        => Ok(await reports.DistributionForOwnerAsync(id, identity.Get(HttpContext), token));

    [HttpGet("quizzes/{id:guid}/leaderboard")]
    public async Task<IActionResult> Catalog(Guid id, [FromQuery] ListOptions options, CancellationToken token)
        => Ok(await reports.BoardAsync(id, true, identity.Get(HttpContext), options, token));

    [AllowAnonymous, HttpGet("runs/{id:guid}/leaderboard")]
    public async Task<IActionResult> Board(Guid id, [FromQuery] ListOptions options, CancellationToken token)
        => Ok(await reports.BoardAsync(id, false, identity.Get(HttpContext), options, token));

    [AllowAnonymous, HttpGet("attempts/mine")]
    public async Task<IActionResult> Mine([FromQuery] ListOptions options, CancellationToken token)
        => Ok(await reports.MineAsync(identity.Get(HttpContext), options, token));

    [AllowAnonymous, HttpGet("participants/{id:guid}/attempts")]
    public async Task<IActionResult> History(Guid id, [FromQuery] ListOptions options, CancellationToken token)
        => Ok(await reports.HistoryAsync(id, identity.Get(HttpContext), options, token));
}
