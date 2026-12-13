using Identity.Api.Http;
using Identity.Api.Middleware;
using Identity.Application.Authorization;

namespace Identity.Api.Security;

/// <summary>Validates tenant selection, access permissions, and any required MFA evidence.</summary>
/// <param name="permission">The permission required for the selected tenant, or <see langword="null"/> for unrestricted tenant access.</param>
internal sealed class TenantAuthorizationFilter(string? permission) : IEndpointFilter
{
    /// <summary>The request item key used to store the authorized tenant ID.</summary>
    public const string TenantItemKey = "Identity.TenantId";

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var context = invocation.HttpContext;
        var values = context.Request.Headers["X-Tenant-Id"];

        if (values.Count != 1 || !Guid.TryParseExact(values[0], "D", out var tenantId) || tenantId == Guid.Empty)
            return ApiProblems.Create(400, "invalid-tenant", "A single valid tenant ID is required");

        if (context.Request.RouteValues.TryGetValue("organizationId", out var value) &&
            (!Guid.TryParse(value?.ToString(), out var organizationId) || organizationId != tenantId))
        {
            context.Items[SecurityFailureMonitoringMiddleware.TenantAccessDeniedKey] = true;
            return ApiProblems.Inaccessible();
        }

        var issuer = context.User.FindFirst("iss")?.Value;
        var subject = context.User.FindFirst("sub")?.Value;

        if (string.IsNullOrEmpty(issuer) || string.IsNullOrEmpty(subject))
            return ApiProblems.Create(401, "invalid-identity", "Invalid identity");

        var authorization = context.RequestServices.GetRequiredService<IUserTenantAuthorization>();
        var decision = await authorization.CheckAccessAsync(issuer, subject, tenantId, permission, context.RequestAborted);

        if (decision.Decision == TenantAuthorizationDecision.Inaccessible)
        {
            context.Items[SecurityFailureMonitoringMiddleware.TenantAccessDeniedKey] = true;
            return ApiProblems.Inaccessible();
        }

        if (decision.Decision == TenantAuthorizationDecision.Forbidden)
            return ApiProblems.Create(403, "forbidden", "Insufficient permission");

        if (decision.RequiresMfa && !TenantMfa.IsSatisfied(context))
            return TenantMfa.Required();

        context.Items[TenantItemKey] = tenantId;
        return await next(invocation);
    }
}
