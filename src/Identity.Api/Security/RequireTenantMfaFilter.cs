namespace Identity.Api.Security;

/// <summary>Applies an MFA requirement to an endpoint-filter pipeline.</summary>
internal sealed class RequireTenantMfaFilter : IEndpointFilter
{
    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next) =>
        TenantMfa.IsSatisfied(invocation.HttpContext) ? await next(invocation) : TenantMfa.Required();
}
