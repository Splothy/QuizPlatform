using Application.Administration;
using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Repositories;
using Application.Common.Interfaces.Services;
using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Infrastructure.Play;
using Infrastructure.Live;
using Application.Quizzes.Live;
using Infrastructure.Administration;
using Infrastructure.Editor;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Queries;
using Infrastructure.Persistence.Repositories;
using Infrastructure.Services;
using Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Infrastructure;

public static class ConfigureInfrastructureServices
{
    internal static string ConfigurePool(string connectionString)
    {
        var postgres = new NpgsqlConnectionStringBuilder(connectionString);
        // One shared pool per API process. Keep explicit operator settings, including aliases.
        if (postgres.Pooling && !postgres.ShouldSerialize("Maximum Pool Size"))
            postgres.MaxPoolSize = Math.Max(16, postgres.MinPoolSize);
        return postgres.ConnectionString;
    }

    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration,
        string contentRootPath)
    {
        services.AddDbContext<ApplicationDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "Configure the PostgreSQL connection string 'ConnectionStrings:DefaultConnection'.");
            }

            options.UseNpgsql(ConfigurePool(connectionString))
                .UseSnakeCaseNamingConvention();
        }, optionsLifetime: ServiceLifetime.Singleton);

        services.AddSingleton<DeadlineSignal>();
        services.AddSingleton<LiveSignal>();
        services.AddSingleton<LiveContentCache>();
        services.AddSingleton<LiveStandingsCache>();
        services.AddScoped<LiveGame>();
        services.AddScoped<ILiveGame>(provider => provider.GetRequiredService<LiveGame>());
        services.AddScoped<PlayMaintenance>();
        services.AddScoped<IPlayReports, PlayReports>();
        services.AddScoped<PlayRuns>();
        services.AddScoped<IPlayRuns>(provider => provider.GetRequiredService<PlayRuns>());
        services.AddScoped<PlayEntry>();
        services.AddScoped<IPlayEntry>(provider => provider.GetRequiredService<PlayEntry>());
        services.AddScoped<Attempts>();
        services.AddScoped<IAttempts>(provider => provider.GetRequiredService<Attempts>());
        services.AddScoped<PublicationAccess>();
        services.AddScoped<ILibraryQueries, LibraryQueries>();
        services.AddScoped<IQuizTrash, QuizTrash>();
        services.AddScoped<MediaLibrary>();
        services.AddScoped<IMediaLibrary>(provider => provider.GetRequiredService<MediaLibrary>());
        services.AddSingleton<MediaReader>();
        services.AddSingleton<ImageProcessingQueue>();
        services.AddScoped<MediaCleanup>();
        services.AddScoped<IMediaCleanup>(provider => provider.GetRequiredService<MediaCleanup>());
        services.AddScoped<QuizEditor>();
        services.AddScoped<IQuizEditor>(provider => provider.GetRequiredService<QuizEditor>());
        var mediaStorage = new MediaStorageSettings(configuration);
        services.AddSingleton(mediaStorage);
        if (mediaStorage.ServiceUrl != null)
            services.AddSingleton<IMediaStore, S3MediaStore>();
        else
            services.AddSingleton<IMediaStore, LocalMediaStore>();
        services.AddSingleton<AnalyticsCache>();
        services.AddSingleton<TechnicalCounters>();
        services.AddSingleton<MonitoringStore>();
        services.AddSingleton<RuntimeSampler>();
        services.AddScoped<ITechnicalMonitoring, TechnicalMonitoring>();
        services.AddScoped<IPlatformAnalytics, PlatformAnalytics>();
        services.AddScoped<AdminAudit>();
        services.AddScoped<IAvatarCatalog, AvatarCatalog>();
        services.AddScoped<IAdminQueries, AdminQueries>();
        services.AddScoped<ICategoryProposals, CategoryProposals>();
        services.AddScoped<IModeration, Moderation>();
        services.AddScoped<INotices, Notices>();
        services.AddSingleton<EditorActivity>();
        services.AddScoped<AdaptiveCleanup>();
        services.AddScoped<TrashCleanup>();
        services.AddScoped<UserAdministration>();
        services.AddScoped<IUserAdministration>(provider => provider.GetRequiredService<UserAdministration>());
        services.AddScoped<ISettingsService, SettingsService>();
        services.AddScoped<CategoryRepository>();
        services.AddScoped<ICategoryRepository>(provider => provider.GetRequiredService<CategoryRepository>());
        services.AddScoped<ICategoryQueries>(provider => provider.GetRequiredService<CategoryRepository>());
        services.AddScoped<QuizWriteGuard>();
        services.AddScoped<QuizRepository>();
        services.AddScoped<IQuizRepository>(provider => provider.GetRequiredService<QuizRepository>());
        services.AddScoped<IQuizQueries>(provider => provider.GetRequiredService<QuizRepository>());
        services.AddScoped<IQuizImageQueries, QuizImageQueries>();
        services.AddScoped<IQuizImageRepository, QuizImageRepository>();
        services.AddScoped<ITransactionRunner, TransactionRunner>();
        services.AddScoped<INotificationService, QuizNotificationService>();
        services.AddOptions<FileStorageSettings>()
            .Bind(configuration.GetSection(FileStorageSettings.SectionName))
            .PostConfigure(settings => settings.RootPath = Path.GetFullPath(settings.RootPath, contentRootPath));
        services.AddScoped<IFileStorage, LocalFileStorage>();

        return services;
    }
}
