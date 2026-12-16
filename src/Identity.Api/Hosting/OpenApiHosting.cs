using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;

namespace Identity.Api.Hosting;

/// <summary>Configures the API's OpenAPI document and operation metadata.</summary>
internal static class OpenApiHosting
{
    private const string BearerScheme = "Bearer";

    /// <summary>Registers the API's OpenAPI document, bearer scheme, and common operation metadata.</summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="configuration">The application configuration.</param>
    internal static void AddApiOpenApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[BearerScheme] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT"
                };
                return Task.CompletedTask;
            });
            options.AddOperationTransformer((operation, context, _) =>
            {
                if (context.Description.RelativePath?.StartsWith("v1/", StringComparison.OrdinalIgnoreCase) == true)
                {
                    if (configuration.GetValue<bool>("Iam:Enabled") &&
                        configuration.GetValue<bool>("Iam:SharedRateLimitingEnabled"))
                    {
                        operation.Responses ??= new OpenApiResponses();
                        foreach (var (status, description) in new[]
                        {
                            ("429", "The shared request budget was exhausted."),
                            ("503", "The shared request protection is unavailable.")
                        })
                        {
                            operation.Responses.TryAdd(status, new OpenApiResponse
                            {
                                Description = description,
                                Content = new Dictionary<string, OpenApiMediaType>
                                {
                                    ["application/problem+json"] = new() { Schema = new OpenApiSchema { Type = JsonSchemaType.Object } }
                                }
                            });
                        }
                    }
                    OpenApiRequestMetadata.AddCorrelationId(operation);
                    OpenApiRequestMetadata.AddCommonResponseHeaders(operation);
                }

                var metadata = context.Description.ActionDescriptor.EndpointMetadata;

                if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(BearerScheme, context.Document)] = []
                    });
                }

                return Task.CompletedTask;
            });
        });
    }
}
