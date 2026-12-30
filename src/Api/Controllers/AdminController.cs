using Api.Modules;
using Application.Administration;
using Domain.Accounts;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Authorize(Roles = AccountRoles.Administrators)]
[Route("api/admin")]
public sealed class AdminController(IAdminQueries queries, ISettingsService settings, ISender sender) : ControllerBase
{
    [HttpGet("analytics")]
    [ProducesResponseType<AnalyticsReport>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Analytics([FromQuery] AnalyticsFilter filter,
        [FromServices] IPlatformAnalytics analytics, CancellationToken token)
        => Ok(await analytics.ReportAsync(filter, token));

    [HttpGet("analytics/online")]
    [ProducesResponseType<OnlinePlayers>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Online([FromServices] IPlatformAnalytics analytics, CancellationToken token)
        => Ok(await analytics.OnlineAsync(token));

    [Authorize(Roles = AccountRoles.SuperAdmin)]
    [HttpGet("monitoring")]
    [ProducesResponseType<MonitoringReport>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Monitoring([FromServices] ITechnicalMonitoring monitoring,
        [FromServices] LiveBus live, CancellationToken token)
        => Ok(await monitoring.ReportAsync(live.ConnectionCount, token));

    [HttpGet("overview")]
    public async Task<IActionResult> Overview(CancellationToken token)
        => Ok(await queries.OverviewAsync(token));

    [HttpGet("live-games")]
    public async Task<IActionResult> Games([FromQuery] ListOptions options, CancellationToken token)
        => Ok(await queries.ActiveGamesAsync(options, token));

    [HttpGet("quizzes")]
    public async Task<IActionResult> Quizzes([FromQuery] ListOptions options, Guid? ownerId, string? status,
        CancellationToken token) => Ok(await queries.QuizzesAsync(options, ownerId, status, token));

    [HttpGet("categories")]
    public async Task<IActionResult> Categories([FromQuery] ListOptions options, bool? used, CancellationToken token)
        => Ok(await queries.CategoriesAsync(options, used, token));

    [HttpGet("audit")]
    public async Task<IActionResult> Audit([FromQuery] ListOptions options, Guid? actorId, Guid? targetId,
        CancellationToken token) => Ok(await queries.AuditAsync(options, actorId, targetId, token));

    [HttpGet("settings")]
    [ProducesResponseType<SettingsInput>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Settings(CancellationToken token) => Ok(await settings.GetAsync(token));

    [Authorize(Roles = AccountRoles.SuperAdmin)]
    [HttpPut("settings")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Update(SettingsInput request, CancellationToken token)
    {
        await sender.Send(new UpdateSettings(request), token);
        return NoContent();
    }
}
