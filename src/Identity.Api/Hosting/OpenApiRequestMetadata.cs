using Microsoft.OpenApi;

namespace Identity.Api.Hosting;

/// <summary>Adds common request and response metadata to OpenAPI operations.</summary>
internal static class OpenApiRequestMetadata
{
    /// <summary>Documents the required tenant-selection header for an endpoint.</summary>
    /// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
    /// <param name="builder">The endpoint convention builder to configure.</param>
    /// <returns>The configured builder.</returns>
    internal static TBuilder DescribeTenantHeader<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            AddParameter(operation, "X-Tenant-Id", ParameterLocation.Header, true, JsonSchemaType.String,
                "The selected tenant's organization ID.", "uuid");
            return Task.CompletedTask;
        });

    /// <summary>Documents ETag response headers for the specified response statuses.</summary>
    /// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
    /// <param name="builder">The endpoint convention builder to configure.</param>
    /// <param name="statuses">The response status codes whose ETags should be documented.</param>
    /// <returns>The configured builder.</returns>
    internal static TBuilder DescribeVersionResponse<TBuilder>(this TBuilder builder, params string[] statuses) where TBuilder : IEndpointConventionBuilder =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            foreach (var status in statuses)
            {
                if (operation.Responses is null || !operation.Responses.TryGetValue(status, out var result) || result is not OpenApiResponse response)
                    throw new InvalidOperationException($"OpenAPI response {status} is required to describe its ETag.");

                response.Headers ??= new Dictionary<string, IOpenApiHeader>();
                response.Headers["ETag"] = new OpenApiHeader
                {
                    Description = "The quoted resource ETag to use in If-Match.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                };
            }

            return Task.CompletedTask;
        });

    /// <summary>Documents the required idempotency-key request header for an endpoint.</summary>
    /// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
    /// <param name="builder">The endpoint convention builder to configure.</param>
    /// <returns>The configured builder.</returns>
    internal static TBuilder DescribeIdempotencyKey<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            AddParameter(operation, "Idempotency-Key", ParameterLocation.Header, true, JsonSchemaType.String,
                "A request key containing 1 to 128 ASCII letters, digits, hyphens, underscores or periods.",
                minLength: 1, maxLength: 128, pattern: "^[A-Za-z0-9._-]+$");
            return Task.CompletedTask;
        });

    /// <summary>Documents the required If-Match header used for optimistic concurrency.</summary>
    /// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
    /// <param name="builder">The endpoint convention builder to configure.</param>
    /// <returns>The configured builder.</returns>
    internal static TBuilder DescribeExpectedVersion<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            AddParameter(operation, "If-Match", ParameterLocation.Header, true, JsonSchemaType.String,
                "The resource's quoted nonnegative 64-bit numeric version ETag.",
                minLength: 3, maxLength: 21, pattern: "^\"[0-9]{1,19}\"$");
            return Task.CompletedTask;
        });

    /// <summary>Documents cursor and page-size query parameters for an endpoint.</summary>
    /// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
    /// <param name="builder">The endpoint convention builder to configure.</param>
    /// <param name="sort">The optional alphabetical sort value supported by the endpoint.</param>
    /// <returns>The configured builder.</returns>
    internal static TBuilder DescribePagination<TBuilder>(this TBuilder builder, string? sort = null) where TBuilder : IEndpointConventionBuilder =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            AddParameter(operation, "cursor", ParameterLocation.Query, false, JsonSchemaType.String,
                "The cursor returned by a previous page. Keep sort and search unchanged.", minLength: sort is null ? 43 : 1, maxLength: sort is null ? 43 : 8192);
            AddParameter(operation, "pageSize", ParameterLocation.Query, false, JsonSchemaType.Integer,
                "Page size from 1 through 100; defaults to 25.", "int32", minimum: "1", maximum: "100");
            if (sort is not null)
            {
                AddParameter(operation, "sort", ParameterLocation.Query, false, JsonSchemaType.String,
                    $"Use '{sort}' for alphabetical ordering; omit for ID ordering.");
                AddParameter(operation, "search", ParameterLocation.Query, false, JsonSchemaType.String,
                    "Optional search text, used with alphabetical ordering.", maxLength: 320);
            }
            return Task.CompletedTask;
        });

    /// <summary>Documents the optional invitation status view.</summary>
    /// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
    /// <param name="builder">The endpoint convention builder to configure.</param>
    /// <returns>The configured builder.</returns>
    internal static TBuilder DescribeInvitationView<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            AddParameter(operation, "view", ParameterLocation.Query, false, JsonSchemaType.String,
                "Use 'pending' for unexpired pending invitations or 'history' for other statuses; omit for all.");
            AddParameter(operation, "email", ParameterLocation.Query, false, JsonSchemaType.String,
                "Case-insensitive email substring; keep unchanged when paging.", maxLength: 320);
            AddParameter(operation, "status", ParameterLocation.Query, false, JsonSchemaType.String,
                "Effective invitation status: pending, accepted, revoked, or expired; keep unchanged when paging.");
            return Task.CompletedTask;
        });

    /// <summary>Documents chronological ordering for tenant audit records.</summary>
    /// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
    /// <param name="builder">The endpoint convention builder to configure.</param>
    /// <returns>The configured builder.</returns>
    internal static TBuilder DescribeAuditSort<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            AddParameter(operation, "sort", ParameterLocation.Query, false, JsonSchemaType.String,
                "Use 'recent' for newest-first ordering; omit for ID ordering. Keep the sort unchanged when paging.");
            AddParameter(operation, "action", ParameterLocation.Query, false, JsonSchemaType.String,
                "Exact event type; requires sort=recent. Keep unchanged when paging.", maxLength: 128);
            AddParameter(operation, "from", ParameterLocation.Query, false, JsonSchemaType.String,
                "Inclusive start instant with timezone; requires sort=recent. Keep unchanged when paging.", "date-time");
            AddParameter(operation, "until", ParameterLocation.Query, false, JsonSchemaType.String,
                "Exclusive end instant with timezone; requires sort=recent. Keep unchanged when paging.", "date-time");
            return Task.CompletedTask;
        });

    /// <summary>Documents the optional bounded membership user-ID filter.</summary>
    /// <typeparam name="TBuilder">The endpoint convention builder type.</typeparam>
    /// <param name="builder">The endpoint convention builder to configure.</param>
    /// <returns>The configured builder.</returns>
    internal static TBuilder DescribeMembershipUserIds<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = "userId",
                In = ParameterLocation.Query,
                Description = "Repeat for up to 25 user IDs; do not combine with cursor or pageSize.",
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                    MinItems = 1,
                    MaxItems = 25
                }
            });
            return Task.CompletedTask;
        });

    /// <summary>Adds the optional correlation-ID header parameter to an operation.</summary>
    /// <param name="operation">The OpenAPI operation to update.</param>
    internal static void AddCorrelationId(OpenApiOperation operation) =>
        AddParameter(operation, "X-Correlation-Id", ParameterLocation.Header, false, JsonSchemaType.String,
            "An optional correlation ID containing 1 to 64 ASCII letters, digits, hyphens, underscores or periods.",
            minLength: 1, maxLength: 64, pattern: "^[A-Za-z0-9._-]+$");

    /// <summary>Documents correlation and retry headers on every response of an operation.</summary>
    /// <param name="operation">The OpenAPI operation to update.</param>
    internal static void AddCommonResponseHeaders(OpenApiOperation operation)
    {
        if (operation.Responses is null)
            throw new InvalidOperationException("OpenAPI responses are required to describe response headers.");

        foreach (var (status, result) in operation.Responses)
        {
            if (result is not OpenApiResponse response)
                throw new InvalidOperationException($"OpenAPI response {status} cannot describe response headers.");

            response.Headers ??= new Dictionary<string, IOpenApiHeader>();
            response.Headers["X-Correlation-Id"] = new OpenApiHeader
            {
                Description = "The correlation ID assigned to the request.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }
            };

            if (status is "429" or "503")
            {
                response.Headers["Retry-After"] = new OpenApiHeader
                {
                    Description = "The number of seconds to wait before retrying.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                };
            }
        }
    }

    private static void AddParameter(OpenApiOperation operation, string name, ParameterLocation location, bool required,
        JsonSchemaType type, string description, string? format = null, int? minLength = null, int? maxLength = null,
        string? pattern = null, string? minimum = null, string? maximum = null)
    {
        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = name,
            In = location,
            Required = required,
            Description = description,
            Schema = new OpenApiSchema
            {
                Type = type,
                Format = format,
                MinLength = minLength,
                MaxLength = maxLength,
                Pattern = pattern,
                Minimum = minimum,
                Maximum = maximum
            }
        });
    }
}
