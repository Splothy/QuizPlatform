using System.Threading.RateLimiting;
using System.Security.Cryptography.X509Certificates;
using Application.Accounts;
using Application.Common.Interfaces.Services;
using Infrastructure.Identity;
using Infrastructure.Persistence;
using Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Modules;

public static class AccountModule
{
    public const string GoogleCallback = "/auth/google";

    public static void AddAccounts(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddSingleton(TimeProvider.System);
        var keys = services.AddDataProtection().SetApplicationName("QuizPlatform")
            .PersistKeysToDbContext<ApplicationDbContext>();
        if (configuration["DataProtection:Certificate"] is { Length: > 0 } pfx)
        {
            var certificate = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(pfx),
                configuration["DataProtection:Password"], X509KeyStorageFlags.EphemeralKeySet);
            using var key = certificate.GetRSAPrivateKey();
            if (key == null) throw new InvalidOperationException("Data Protection requires an RSA private key.");
            keys.ProtectKeysWithCertificate(certificate);
        }
        else if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException("Configure DataProtection:Certificate before starting outside Development.");
        }
        services.AddIdentityCore<Account>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 12;
            options.Password.RequiredUniqueChars = 1;
            options.Password.RequireDigit = options.Password.RequireLowercase =
                options.Password.RequireNonAlphanumeric = options.Password.RequireUppercase = false;
            options.Lockout.AllowedForNewUsers = true;
        }).AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();

        services.AddScoped<OwnerSetup>();
        services.AddScoped<IAccountAccess, AccountAccess>();
        services.AddSingleton<AccountCleanup>();
        services.AddHostedService(sp => sp.GetRequiredService<AccountCleanup>());
        services.AddHostedService<AttemptDeadlines>();
        services.AddScoped<PlayerIdentity>();
        services.AddScoped<IGoogleAccounts, GoogleAccounts>();
        services.AddScoped<IAccountRegistration, AccountRegistration>();
        if (configuration.GetValue<bool>("Mail:Local"))
        {
            var database = new Npgsql.NpgsqlConnectionStringBuilder(configuration.GetConnectionString("DefaultConnection"));
            if (!environment.IsDevelopment() || database.Host is not ("127.0.0.1" or "localhost" or "::1"))
                throw new InvalidOperationException("Local mail requires Development and a local database.");
            services.AddSingleton<IAccountEmail, LocalAccountEmail>();
        }
        else
        {
            services.AddSingleton<GmailSender>();
            services.AddHttpClient<IAccountEmail, GmailAccountEmail>(client => client.Timeout = TimeSpan.FromSeconds(15));
        }
        services.AddScoped<SessionStore>();
        services.AddScoped<ISessionStore>(provider => provider.GetRequiredService<SessionStore>());
        services.AddScoped<AccountLifecycle>();
        services.AddScoped<EmailCodes>();
        services.AddScoped<IAccountManagement, AccountManagement>();
        services.AddScoped<AccountCookies>();
        services.AddScoped<ICurrentAccount>(sp => sp.GetRequiredService<AccountCookies>());

        var auth = services.AddAuthentication(AccountCookies.Scheme)
            .AddCookie(AccountCookies.Scheme, options =>
            {
                options.Cookie.Name = "__Host-quiz";
                options.Cookie.Path = "/";
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = TimeSpan.FromDays(7);
                options.SlidingExpiration = false;
                options.EventsType = typeof(AccountCookies);
            })
            .AddCookie(AccountCookies.External, options =>
            {
                options.Cookie.Name = "__Host-quiz-google";
                options.Cookie.Path = "/";
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
                options.Cookie.MaxAge = options.ExpireTimeSpan;
                options.SlidingExpiration = false;
            });
        var google = configuration.GetSection("Google");
        if (!string.IsNullOrWhiteSpace(google["ClientId"]) && !string.IsNullOrWhiteSpace(google["ClientSecret"]))
        {
            if (string.IsNullOrWhiteSpace(google["PublicOrigin"]))
                throw new InvalidOperationException("Google login requires Google:PublicOrigin.");
            auth.AddGoogle(options =>
            {
                options.ClientId = google["ClientId"]!;
                options.ClientSecret = google["ClientSecret"]!;
                options.SignInScheme = AccountCookies.External;
                options.CallbackPath = "/api/signin-google";
                options.RemoteAuthenticationTimeout = TimeSpan.FromMinutes(5);
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.Path = options.CallbackPath;
                options.ClaimActions.MapJsonKey("verified", "verified_email");
                options.ClaimActions.MapJsonKey("verified", "email_verified");
                options.SaveTokens = false;
                options.Events.OnRemoteFailure = context =>
                {
                    context.HandleResponse();
                    if (context.Properties?.RedirectUri == GoogleCallback)
                        context.Response.Redirect(GoogleCallback + "?error=cancelled");
                    else
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
            });
        }

        services.AddAuthorization(options =>
        {
            options.DefaultPolicy = options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser().RequireClaim(AccountCookies.Full, "true").Build();
            options.AddPolicy(AccountCookies.AnySession, policy => policy.RequireAuthenticatedUser());
        });
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-Token";
            options.Cookie.Name = "__Host-quiz-csrf";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.IsEssential = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Keep state reads independent of slow image transfers and time-sensitive answers.
            options.AddConcurrencyLimiter("live-state", limit =>
            {
                limit.PermitLimit = 32;
                limit.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
                limit.QueueLimit = 512;
            });
            // Limit simultaneous response buffers, not the number of participants in a room.
            options.AddConcurrencyLimiter("live-media", limit =>
            {
                limit.PermitLimit = 32;
                limit.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
                limit.QueueLimit = 2048;
            });
            // A classroom can share one public address. Bound the whole network even for first visits.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName != "join")
                    return RateLimitPartition.GetNoLimiter("other");
                return RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
                    _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromMinutes(1), PermitLimit = 600 });
            });
            options.AddPolicy("join", context =>
            {
                var device = context.RequestServices.GetRequiredService<PlayerIdentity>().Read(context).Device;
                return device == Guid.Empty ? RateLimitPartition.GetNoLimiter(Guid.Empty) :
                    RateLimitPartition.GetFixedWindowLimiter(device,
                        _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromMinutes(1), PermitLimit = 60 });
            });
            options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
                (context.Connection.RemoteIpAddress?.ToString() ?? "local") + context.GetEndpoint()?.DisplayName, _ => new FixedWindowRateLimiterOptions
                {
                    Window = TimeSpan.FromMinutes(1), PermitLimit = 60
                }));
        });
    }
}
