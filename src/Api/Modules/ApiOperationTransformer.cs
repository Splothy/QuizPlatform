using Api.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi;

namespace Api.Modules;

internal sealed class ApiOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        var api = context.Description;
        if (api.ActionDescriptor is not ControllerActionDescriptor action) return Task.CompletedTask;

        void Header(string name, string description)
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = name, In = ParameterLocation.Header, Required = true,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }, Description = description
            });
        }

        void Error(string status, string description)
        {
            operation.Responses ??= new OpenApiResponses();
            operation.Responses.TryAdd(status, new OpenApiResponse { Description = description });
        }

        if (api.HttpMethod is "POST" or "PUT" or "DELETE")
        {
            Header("X-CSRF-Token", "Use the token from GET /api/auth/csrf with the same browser cookies.");
            Error("400", "Invalid request or CSRF token. Field validation errors are returned in errors.");
        }

        if (!action.EndpointMetadata.OfType<IAllowAnonymous>().Any())
        {
            Error("401", "Authentication required.");
            Error("403", "Insufficient permissions or incomplete sign-in.");
        }
        if (action.EndpointMetadata.OfType<EnableRateLimitingAttribute>().Any() &&
            !action.EndpointMetadata.OfType<DisableRateLimitingAttribute>().Any())
            Error("429", "Request limit reached.");
        if (api.RelativePath?.StartsWith("api/runs/", StringComparison.Ordinal) == true)
            Error("503", "Temporary storage or service outage. Refresh the game state before retrying.");

        // Result and report actions are on ResultsController and need no active tab.
        if (action.ControllerTypeInfo.AsType() == typeof(PlayController) &&
            api.RelativePath?.StartsWith("api/attempts/", StringComparison.Ordinal) == true)
        {
            Header("X-Quiz-Tab", "UUID of the browser tab.");
            Header("X-Quiz-Epoch", "Current attempt epoch.");
            Error("400", "Missing or invalid attempt headers, body or CSRF token.");
            Error("404", "Attempt or resource unavailable.");
            Error("409", "Attempt state changed. Refresh progress before retrying.");
        }
        return Task.CompletedTask;
    }
}
