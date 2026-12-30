using System.Security.Cryptography;
using System.Text.Json;
using Api.Settings;
using Application.Quizzes.Editor;
using Application.Quizzes.Live;
using Infrastructure.Live;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Api.Modules;

public sealed class LiveTickets(IDataProtectionProvider provider)
{
    private readonly ITimeLimitedDataProtector protector = provider.CreateProtector("QuizPlatform.Live.v1")
        .ToTimeLimitedDataProtector();

    public string Issue(LiveIdentity identity) => protector.Protect(JsonSerializer.Serialize(identity), TimeSpan.FromMinutes(1));

    public LiveIdentity? Read(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048) return null;
        try { return JsonSerializer.Deserialize<LiveIdentity>(protector.Unprotect(value)); }
        catch (Exception e) when (e is CryptographicException or FormatException or JsonException) { return null; }
    }
}

internal sealed class LiveGate(RequestDelegate next, Infrastructure.Administration.RuntimeSampler runtime)
{
    public async Task InvokeAsync(HttpContext context, LiveTickets tickets, IOptions<CorsSettings> cors)
    {
        if (context.Request.Path.StartsWithSegments("/hubs/live"))
        {
            var request = context.Request;
            var origin = request.Headers.Origin.ToString();
            if (!request.IsHttps || string.IsNullOrWhiteSpace(origin) ||
                !cors.Value.AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            var header = request.Headers.Authorization.ToString();
            var value = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] :
                request.Headers.Upgrade.ToString().Equals("websocket", StringComparison.OrdinalIgnoreCase)
                    ? request.Query["access_token"].ToString() : null;
            if (tickets.Read(value) is not { } who)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            context.Items[typeof(LiveIdentity)] = who;
            // Exclude negotiate requests. Completed games can still be delivering their final event.
            if (request.Headers.Upgrade.ToString().Equals("websocket", StringComparison.OrdinalIgnoreCase)
                || HttpMethods.IsConnect(request.Method))
            {
                runtime.TransportOpened();
                try { await next(context); }
                finally { runtime.TransportClosed(); }
                return;
            }
        }
        await next(context);
    }
}

public sealed class LiveHub(LiveGame game, LiveBus bus) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Context.GetHttpContext()?.Items[typeof(LiveIdentity)] is not LiveIdentity who)
        {
            Context.Abort();
            return;
        }
        bus.Add(who, Context);
        try
        {
            var revision = await game.ConnectAsync(who, Context.ConnectionId, Context.ConnectionAborted);
            Context.Items[typeof(LiveIdentity)] = who;
            await Groups.AddToGroupAsync(Context.ConnectionId, who.RunId.ToString());
            await Clients.Caller.SendAsync("Ready", new { who.RunId, who.Host, revision });
        }
        catch (EditorException) { Context.Abort(); }
        finally
        {
            if (!Context.Items.ContainsKey(typeof(LiveIdentity))) bus.Remove(Context.ConnectionId);
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (!bus.Remove(Context.ConnectionId)) return;
        if (Context.Items[typeof(LiveIdentity)] is LiveIdentity who)
        {
            try { await game.LeaveAsync(who, Context.ConnectionId, CancellationToken.None); }
            catch (EditorException e) when (e.Status == 404) { }
        }
    }
}

internal sealed class LiveDeadlines(IServiceScopeFactory scopes, LiveSignal signal, ILogger<LiveDeadlines> logger)
    : BackgroundService
{
    // Reconcile the previous process's sockets and overdue rounds before Kestrel accepts clients.
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await DatabaseAvailability.DuringStartupAsync(async token =>
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<LiveGame>().CheckAsync(true, token);
        }, logger, cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(3);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                delay = await scope.ServiceProvider.GetRequiredService<LiveGame>().CheckAsync(false, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(e, "Live deadline processing failed.");
            }
            await signal.WaitAsync(delay, stoppingToken);
        }
    }
}
