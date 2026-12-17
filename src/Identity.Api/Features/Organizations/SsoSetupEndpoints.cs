using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Api.Security;
using Identity.Application.Features.Organizations.Sso;
using Identity.Application.Identity;
using Identity.Contracts.V1.Organizations;
using Identity.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Identity.Api.Features.Organizations;

/// <summary>Maps organization SSO setup endpoints.</summary>
internal static class SsoSetupEndpoints
{
    /// <summary>Maps the opt-in self-service ticket endpoint.</summary>
    /// <param name="app">The application on which to map the endpoint.</param>
    public static void MapSsoSetup(this WebApplication app)
    {
        var group = app.MapGroup("/v1/organizations/{organizationId:guid}/sso")
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.TenantMutationRateLimit)
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.OrganizationWrite))
            .DescribeTenantHeader();
        group.MapPost("/setup", StartAsync)
            .WithSummary("Request an organization-scoped SSO setup link")
            .Produces<SsoSetupResponse>().ProducesProblem(400).Produces(401).ProducesProblem(403)
            .ProducesProblem(404).ProducesProblem(409).ProducesProblem(429).ProducesProblem(503);
        group.MapGet("", StatusAsync).WithSummary("Read the organization's SSO status")
            .Produces<SsoStatusResponse>().ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404)
            .ProducesProblem(409).ProducesProblem(429);
        group.MapPost("/activate", ActivateAsync).WithSummary("Verify and activate the organization's SSO connection")
            .Produces<SsoStatusResponse>().ProducesProblem(400).Produces(401).ProducesProblem(403)
            .ProducesProblem(404).ProducesProblem(409).ProducesProblem(429).ProducesProblem(503);
        group.MapPost("/disable", DisableAsync).WithSummary("Disable application access through the organization's SSO connection")
            .Produces<SsoStatusResponse>().ProducesProblem(400).Produces(401).ProducesProblem(403)
            .ProducesProblem(404).ProducesProblem(409).ProducesProblem(429).ProducesProblem(503);
    }

    private static async Task<IResult> StatusAsync(HttpContext context, Guid organizationId, SsoSetupService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var result = await service.GetAsync(TenantHttp.Issuer(context), TenantHttp.Subject(context), organizationId, cancellationToken);
        return StatusResult(result.Status, read: true);
    }

    private static async Task<IResult> ActivateAsync(HttpContext context, Guid organizationId, SsoSetupService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            var result = await service.ActivateAsync(TenantHttp.Issuer(context), TenantHttp.Subject(context),
                organizationId, TenantHttp.Correlation(context), cancellationToken);
            if (result.Status == SsoSetupStatus.Disabled)
                return ApiProblems.Create(409, "sso-disabled", "Disabled SSO cannot yet be reactivated");
            return StatusResult(result.Status, read: false);
        }
        catch (IdentityProviderUnavailableException)
        {
            context.Response.Headers.RetryAfter = "30";
            return ApiProblems.Create(503, "identity-provider-unavailable", "Identity provider unavailable");
        }
    }

    private static async Task<IResult> DisableAsync(HttpContext context, Guid organizationId, SsoSetupService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            var result = await service.DisableAsync(TenantHttp.Issuer(context), TenantHttp.Subject(context),
                organizationId, TenantHttp.Correlation(context), cancellationToken);
            return StatusResult(result.Status, read: false);
        }
        catch (IdentityProviderUnavailableException)
        {
            context.Response.Headers.RetryAfter = "30";
            return ApiProblems.Create(503, "sso-revocation-pending", "Application access is disabled; setup session revocation needs retrying");
        }
    }

    private static IResult StatusResult(SsoSetupStatus status, bool read) => status switch
    {
        SsoSetupStatus.Active => Results.Ok(new SsoStatusResponse("active")),
        SsoSetupStatus.Disabled => Results.Ok(new SsoStatusResponse("disabled")),
        SsoSetupStatus.NotReady when read => Results.Ok(new SsoStatusResponse("pending")),
        SsoSetupStatus.NotConfigured when read => Results.Ok(new SsoStatusResponse("not-configured")),
        SsoSetupStatus.NotReady => ApiProblems.Create(409, "sso-not-ready", "SSO setup or domain verification is not complete"),
        SsoSetupStatus.NotConfigured => ApiProblems.Create(409, "sso-not-configured", "SSO setup has not been started"),
        SsoSetupStatus.ProviderConflict => ApiProblems.Create(409, "sso-connection-conflict", "SSO connection requires operator attention"),
        SsoSetupStatus.Inaccessible => ApiProblems.Inaccessible(),
        SsoSetupStatus.Forbidden => ApiProblems.Create(403, "forbidden", "Insufficient permission"),
        _ => throw new InvalidOperationException("Unknown SSO setup status.")
    };

    private static async Task<IResult> StartAsync(HttpContext context, Guid organizationId, SsoSetupService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            var result = await service.StartAsync(TenantHttp.Issuer(context), TenantHttp.Subject(context),
                organizationId, TenantHttp.Correlation(context), cancellationToken);
            return result.Status switch
            {
                SsoSetupStatus.Created => Results.Ok(new SsoSetupResponse(result.Ticket!.AbsoluteUri)),
                SsoSetupStatus.Inaccessible => ApiProblems.Inaccessible(),
                SsoSetupStatus.Forbidden => ApiProblems.Create(403, "forbidden", "Insufficient permission"),
                SsoSetupStatus.Disabled => ApiProblems.Create(409, "sso-disabled", "SSO setup is disabled for this organization"),
                SsoSetupStatus.ProviderConflict => ApiProblems.Create(409, "sso-connection-conflict", "SSO connection requires operator attention"),
                _ => throw new InvalidOperationException("Unknown SSO setup result.")
            };
        }
        catch (SsoProviderException exception)
        {
            return exception.Failure switch
            {
                SsoProviderFailure.Rejected => ApiProblems.Create(503, "sso-provider-rejected", "Identity provider rejected setup; check plan and permissions"),
                SsoProviderFailure.Conflict => ApiProblems.Create(409, "sso-connection-conflict", "SSO connection requires operator attention"),
                SsoProviderFailure.RateLimited => RateLimited(context),
                _ => throw new InvalidOperationException("Unknown SSO provider failure.")
            };
        }
        catch (IdentityProviderUnavailableException)
        {
            context.Response.Headers.RetryAfter = "30";
            return ApiProblems.Create(503, "identity-provider-unavailable", "Identity provider unavailable");
        }
    }

    private static IResult RateLimited(HttpContext context)
    {
        context.Response.Headers.RetryAfter = "30";
        return ApiProblems.Create(429, "sso-provider-rate-limited", "Identity provider rate limit reached");
    }
}
