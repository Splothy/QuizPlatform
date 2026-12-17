using Api.Filters;
using Api.Modules.Errors;
using Api.Settings;
using FluentValidation;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;

namespace Api.Modules;

public static class SetupModule
{
    public static IServiceCollection AddApiServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddControllers(options =>
        {
            options.Filters.Add<DtoValidationFilter>();
            if (configuration.GetValue<bool>("PublicDemo"))
            {
                options.Filters.Add<PublicDemoFilter>();
            }
        });
        services.AddValidatorsFromAssembly(typeof(SetupModule).Assembly);
        services.AddProblemDetails();
        services.AddExceptionHandler<ValidationExceptionHandler>();
        services.AddOpenApi();

        services.Configure<CorsSettings>(configuration.GetSection(CorsSettings.SectionName));
        services.AddCors();
        services.AddOptions<CorsOptions>().Configure<IOptions<CorsSettings>>((options, settings) =>
        {
            options.AddDefaultPolicy(policy => policy
                .WithOrigins(settings.Value.AllowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod());
        });

        return services;
    }
}
