using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Repositories;
using Application.Common.Interfaces.Services;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Queries;
using Infrastructure.Persistence.Repositories;
using Infrastructure.Services;
using Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Infrastructure;

public static class ConfigureInfrastructureServices
{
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

            options.UseNpgsql(connectionString)
                .UseSnakeCaseNamingConvention();
        });

        services.AddScoped<CategoryRepository>();
        services.AddScoped<ICategoryRepository>(provider => provider.GetRequiredService<CategoryRepository>());
        services.AddScoped<ICategoryQueries>(provider => provider.GetRequiredService<CategoryRepository>());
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
