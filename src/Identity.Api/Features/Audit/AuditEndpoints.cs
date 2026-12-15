using System.Globalization;
using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Api.Security;
using Identity.Application.Features.Audit;
using Identity.Contracts.V1.Audit;
using Identity.Contracts.V1.Pagination;
using Identity.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Identity.Api.Features.Audit;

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
            .DescribeTenantHeader().DescribePagination().DescribeAuditSort()
            .Produces<PageResponse<AuditRecordResponse>>()
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(429);
    }

    private static async Task<IResult> ListAsync(HttpContext context, IAuditReader reader, CancellationToken token)
    {
        context.Response.Headers.CacheControl = "no-store";
        var sort = context.Request.Query["sort"];
        if (sort.Count == 0)
        {
            if (context.Request.Query.ContainsKey("action") || context.Request.Query.ContainsKey("from") || context.Request.Query.ContainsKey("until"))
                return ApiProblems.Create(400, "invalid-audit-filter", "Audit filters require recent sorting");
            return await TenantHttp.Page<AuditRecordDetails, AuditRecordResponse>(context, (id, after, size) => reader.AuditAsync(id, after, size, token), record => record.ToResponse());
        }

        if (sort.Count != 1 || sort[0] != "recent" || !CursorPagination.TryParse(context, out var after, out var size))
            return ApiProblems.Create(400, "invalid-pagination", "Invalid pagination");

        var actions = context.Request.Query["action"];
        if (actions.Count > 1 || (actions.Count == 1 && (actions[0] is not { Length: > 0 and <= 128 } actionValue ||
            actionValue.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-')))) ||
            !TryInstant(context, "from", out var from) || !TryInstant(context, "until", out var until) ||
            (from.HasValue && until.HasValue && from.Value >= until.Value))
            return ApiProblems.Create(400, "invalid-audit-filter", "Invalid audit filter");

        var result = await reader.RecentAsync(TenantHttp.Tenant(context), after, size, actions.Count == 1 ? actions[0] : null, from, until, token);
        return result is null
            ? ApiProblems.Create(400, "invalid-pagination", "Invalid pagination")
            : Results.Ok(new PageResponse<AuditRecordResponse>([.. result.Items.Select(record => record.ToResponse())], CursorPagination.Encode(result.NextId)));
    }

    private static bool TryInstant(HttpContext context, string name, out DateTimeOffset? result)
    {
        result = null;
        var values = context.Request.Query[name];
        if (values.Count == 0)
            return true;
        if (values.Count != 1 || values[0] is not { Length: >= 20 and <= 40 } value ||
            value[10] != 'T' || !(value.EndsWith('Z') || value.AsSpan(10).Contains('+') || value.AsSpan(10).Contains('-')) ||
            !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return false;
        result = parsed;
        return true;
    }
}
