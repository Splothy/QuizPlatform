using Application.Common.Behaviours;
using Application.Quizzes;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Application;

public static class ConfigureApplicationServices
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        var assembly = typeof(ConfigureApplicationServices).Assembly;

        services.AddValidatorsFromAssembly(assembly);
        services.AddScoped<QuizImageFileMutation>();
        services.AddMediatR(configuration =>
        {
            configuration.RegisterServicesFromAssembly(assembly);
            configuration.AddOpenBehavior(typeof(ValidationBehaviour<,>));
        });

        return services;
    }
}
