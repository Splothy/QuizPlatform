using Api.Modules;
using Application;
using Infrastructure;
using Infrastructure.Persistence;

var initializeOwner = args.Contains("--initialize-owner");
var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--initialize-owner").ToArray());

// WebSocket access_token is part of the request URL. Do not log request start/end URLs.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = 4096;
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton<LiveTickets>();
builder.Services.AddSingleton<LiveBus>();
builder.Services.AddSingleton<Application.Quizzes.Live.ILiveEvents>(sp => sp.GetRequiredService<LiveBus>());
builder.Services.AddHostedService<LiveDeadlines>();
builder.Services.AddHostedService<MonitoringWorker>();
builder.Services.AddApiServices(builder.Configuration);
builder.Services.AddApplicationServices();
builder.Services.AddAccounts(builder.Configuration, builder.Environment);
builder.Services.AddInfrastructureServices(builder.Configuration, builder.Environment.ContentRootPath);

var app = builder.Build();

await DatabaseAvailability.DuringStartupAsync(app.Services.InitialiseDatabaseAsync, app.Logger,
    app.Lifetime.ApplicationStopping);

if (initializeOwner)
{
    await using var scope = app.Services.CreateAsyncScope();
    var owner = scope.ServiceProvider.GetRequiredService<Infrastructure.Identity.OwnerSetup>();
    await owner.InitializeAsync(app.Configuration["Owner:Email"]!, app.Configuration["Owner:Password"]!,
        app.Configuration["Owner:Nickname"]!, app.Lifetime.ApplicationStopping);
    return;
}

// TLS termination is opt-in and restricted to explicitly configured immediate proxies.
var proxies = app.Configuration.GetSection("Proxy:KnownProxies").Get<string[]>() ?? [];
if (builder.Configuration["RENDER"] == "true" &&
    builder.Configuration["RENDER_EXTERNAL_HOSTNAME"] is { Length: > 0 } renderHost)
{
    // Render terminates TLS on its public hostname. Keep client IP and host untouched.
    app.Use(async (context, next) =>
    {
        var request = context.Request;
        if (request.Host.Host.Equals(renderHost, StringComparison.OrdinalIgnoreCase) &&
            request.Headers["X-Forwarded-Proto"].ToString().Equals("https", StringComparison.OrdinalIgnoreCase))
            request.Scheme = Uri.UriSchemeHttps;
        await next(context);
    });
}
else if (proxies.Length > 0)
{
    var options = new ForwardedHeadersOptions
    {
        ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto |
            Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor,
        ForwardLimit = 1
    };
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    foreach (var address in proxies) options.KnownProxies.Add(System.Net.IPAddress.Parse(address));
    app.UseForwardedHeaders(options);
}

app.UseMiddleware<RequestMetrics>();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("../openapi/v1.json", "Quiz Platform API v1"));
}

app.UseHttpsRedirection();
// Operational probe must not authenticate the caller or depend on session storage.
app.MapWhen(ctx => HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path == "/health/ready",
    probe => probe.Run(DatabaseAvailability.ReadyAsync));
app.UseCors();
app.UseMiddleware<LiveGate>();
app.UseRateLimiter();
// OAuth must use the same trusted public origin for the challenge and token exchange.
if (app.Configuration["Google:PublicOrigin"] is { Length: > 0 } publicOrigin)
{
    var origin = new Uri(publicOrigin, UriKind.Absolute);
    if (origin.Scheme != Uri.UriSchemeHttps || origin.AbsolutePath != "/" || origin.UserInfo != "" ||
        origin.Query != "" || origin.Fragment != "")
        throw new InvalidOperationException("Google:PublicOrigin must be an HTTPS origin.");
    // The Uri overload adds :443 even when the registered callback omits the default port.
    var publicHost = HostString.FromUriComponent(origin.Authority);
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/api/auth/google") ||
            context.Request.Path == "/api/signin-google")
            context.Request.Host = publicHost;
        await next();
    });
}
app.UseAuthentication();

app.UseAuthorization();

app.UseMiddleware<PlatformAccessMiddleware>();

app.MapControllers();
app.MapPost("/api/internal/cleanup", AccountCleanup.Trigger).AllowAnonymous();
app.MapHub<LiveHub>("/hubs/live", options =>
{
    options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
    options.WebSockets.CloseTimeout = TimeSpan.FromSeconds(2);
}).AllowAnonymous();

app.Run();

public partial class Program
{
}
