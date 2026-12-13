using Auth.Api.Hosting;
using Auth.Api.Http;
using Auth.Api.Security;
using Auth.Application.Features.Audit;
using Auth.Contracts.V1.Audit;
using Auth.Contracts.V1.Pagination;
using Auth.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Auth.Api.Features.Audit;

/// <summary>Defines the tenant audit-record endpoint mappings.</summary>
internal static class AuditEndpoints
{
    /// <summary>Maps tenant audit read endpoints.</summary>
    /// <param name="app">The application on which to map the endpoints.</param>
    public static void MapAudit(this WebApplication app)
    {
        app.MapGet("/v1/audit-records", ListAsync)
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.OnboardingRateLimit)
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.AuditRead))
            .DescribeTenantHeader().DescribePagination()
            .Produces<PageResponse<AuditRecordResponse>>()
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(429);
    }

    private static Task<IResult> ListAsync(HttpContext context, IAuditReader reader, CancellationToken token) =>
        TenantHttp.Page<AuditRecordDetails, AuditRecordResponse>(context, (id, after, size) => reader.AuditAsync(id, after, size, token), record => record.ToResponse());
}
