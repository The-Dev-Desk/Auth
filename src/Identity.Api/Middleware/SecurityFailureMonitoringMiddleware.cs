namespace Identity.Api.Middleware;

/// <summary>Logs sanitized authentication and authorization failure categories for API requests.</summary>
/// <param name="next">The next request delegate in the pipeline.</param>
/// <param name="logger">The logger used to record security failure categories.</param>
internal sealed class SecurityFailureMonitoringMiddleware(RequestDelegate next, ILogger<SecurityFailureMonitoringMiddleware> logger)
{
    /// <summary>The request item key marking a tenant access denial for monitoring.</summary>
    internal static readonly object TenantAccessDeniedKey = new();

    /// <summary>Records sanitized security failure signals after the request completes.</summary>
    /// <param name="context">The current HTTP context.</param>
    /// <returns>A task representing the request processing operation.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);

        if (!context.Request.Path.StartsWithSegments("/v1"))
        {
            return;
        }

        if (context.Response.StatusCode == StatusCodes.Status401Unauthorized)
        {
            logger.LogWarning("IDENTITY_SECURITY_FAILURE authentication");
        }
        else if (context.Response.StatusCode == StatusCodes.Status403Forbidden)
        {
            logger.LogWarning("IDENTITY_SECURITY_FAILURE forbidden");
        }
        else if (context.Response.StatusCode == StatusCodes.Status404NotFound &&
                 context.Items.ContainsKey(TenantAccessDeniedKey))
        {
            logger.LogWarning("IDENTITY_SECURITY_FAILURE tenant_inaccessible");
        }
    }
}
