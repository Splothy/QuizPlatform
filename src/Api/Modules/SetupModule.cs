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
        // MVC view services register the automatic antiforgery filter.
        services.AddControllersWithViews(options =>
        {
            options.Filters.Add<RequestLimitFilter>();
            options.Filters.Add<DtoValidationFilter>();
            options.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute());
        });
        services.AddValidatorsFromAssembly(typeof(SetupModule).Assembly);
        services.AddProblemDetails();
        services.AddExceptionHandler<ValidationExceptionHandler>();
        services.AddExceptionHandler<AdminExceptionHandler>();
        services.AddExceptionHandler<EditorExceptionHandler>();
        services.AddOpenApi(options => options.AddOperationTransformer<ApiOperationTransformer>());

        services.AddOptions<CorsSettings>().Bind(configuration.GetSection(CorsSettings.SectionName))
            .Validate(settings => settings.AllowedOrigins.All(CorsSettings.IsOrigin),
                "Cors:AllowedOrigins requires exact HTTPS origins or local HTTP origins.")
            .ValidateOnStart();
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
