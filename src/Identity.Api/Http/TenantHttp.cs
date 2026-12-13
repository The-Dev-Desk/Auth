using System.Globalization;
using Identity.Api.Middleware;
using Identity.Api.Security;
using Identity.Application.Pagination;
using Identity.Contracts.V1.Pagination;

namespace Identity.Api.Http;

/// <summary>Provides HTTP helpers for tenant-scoped requests, versions, and pagination.</summary>
internal static class TenantHttp
{
    /// <summary>Parses the request's If-Match header as a numeric resource version.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <param name="version">The parsed version, or zero when parsing fails.</param>
    /// <param name="error">The problem response to return when parsing fails.</param>
    /// <returns><see langword="true"/> when one valid version was supplied; otherwise, <see langword="false"/>.</returns>
    internal static bool TryVersion(HttpContext context, out long version, out IResult? error)
    {
        version = 0;
        var values = context.Request.Headers.IfMatch;

        if (values.Count == 0)
        {
            error = ApiProblems.Create(428, "precondition-required", "If-Match is required");
            return false;
        }

        var value = values.Count == 1 ? values[0] : null;

        if (value is not { Length: >= 3 and <= 21 } || value[0] != '"' || value[^1] != '"' ||
            !long.TryParse(value.AsSpan(1, value.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out version))
        {
            error = ApiProblems.Create(400, "invalid-precondition", "If-Match must contain one version ETag");
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>Returns a value with its resource-version ETag and no-store cache policy.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <param name="version">The version to include in the ETag.</param>
    /// <param name="value">The response value.</param>
    /// <returns>An HTTP 200 response containing the value.</returns>
    internal static IResult Versioned(HttpContext context, long version, object value)
    {
        context.Response.Headers.ETag = $"\"{version.ToString(CultureInfo.InvariantCulture)}\"";
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(value);
    }

    /// <summary>Creates the problem response for a stale resource version.</summary>
    /// <returns>A precondition-failed problem response.</returns>
    internal static IResult PreconditionFailed() => ApiProblems.Create(412, "precondition-failed", "Resource version changed");

    /// <summary>Gets the authenticated identity's issuer claim.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <returns>The issuer claim value.</returns>
    internal static string Issuer(HttpContext context) => context.User.FindFirst("iss")!.Value;

    /// <summary>Gets the authenticated identity's subject claim.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <returns>The subject claim value.</returns>
    internal static string Subject(HttpContext context) => context.User.FindFirst("sub")!.Value;

    /// <summary>Gets the tenant ID established by tenant authorization.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <returns>The authorized tenant ID.</returns>
    internal static Guid Tenant(HttpContext context) => (Guid)context.Items[TenantAuthorizationFilter.TenantItemKey]!;

    /// <summary>Gets the correlation ID established by request-context middleware.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <returns>The request correlation ID.</returns>
    internal static string Correlation(HttpContext context) => (string)context.Items[RequestContextMiddleware.CorrelationItemKey]!;

    /// <summary>Reads and maps one tenant-scoped cursor-paginated result page.</summary>
    /// <typeparam name="T">The type of each item returned by the reader.</typeparam>
    /// <typeparam name="TResponse">The type of each item in the HTTP response.</typeparam>
    /// <param name="context">The current HTTP request context.</param>
    /// <param name="read">The function that reads a page for a tenant, cursor, and page size.</param>
    /// <param name="map">The function that maps each item to its response representation.</param>
    /// <returns>An HTTP result containing the mapped page or a pagination problem.</returns>
    internal static async Task<IResult> Page<T, TResponse>(HttpContext context, Func<Guid, Guid?, int, Task<TenantPage<T>>> read,
        Func<T, TResponse> map)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (!CursorPagination.TryParse(context, out var after, out var size))
            return ApiProblems.Create(400, "invalid-pagination", "Invalid pagination");

        var result = await read(Tenant(context), after, size);
        return Results.Ok(new PageResponse<TResponse>([.. result.Items.Select(map)], CursorPagination.Encode(result.NextId)));
    }
}
