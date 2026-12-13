using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;

namespace Identity.Api.Hosting;

/// <summary>Configures the API's OpenAPI document and operation metadata.</summary>
internal static class OpenApiHosting
{
    private const string BearerScheme = "Bearer";

    /// <summary>Registers the API's OpenAPI document, bearer scheme, and common operation metadata.</summary>
    /// <param name="services">The service collection to configure.</param>
    internal static void AddApiOpenApi(this IServiceCollection services)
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
