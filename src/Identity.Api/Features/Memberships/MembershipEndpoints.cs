using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Api.Security;
using Identity.Application.Features.Memberships;
using Identity.Application.Features.Memberships.ChangeRole;
using Identity.Application.Features.Memberships.Remove;
using Identity.Contracts.V1.Memberships;
using Identity.Contracts.V1.Pagination;
using Identity.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static Identity.Api.Http.TenantHttp;

namespace Identity.Api.Features.Memberships;

/// <summary>Defines membership read and mutation endpoint mappings.</summary>
internal static class MembershipEndpoints
{
    /// <summary>Maps membership read and mutation endpoints.</summary>
    /// <param name="app">The application on which to map the endpoints.</param>
    public static void MapMemberships(this WebApplication app)
    {
        app.MapGet("/v1/memberships", ListAsync)
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.ReadRateLimit)
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.MembershipRead))
            .DescribeTenantHeader().DescribePagination().DescribeMembershipUserIds().Produces<PageResponse<MembershipResponse>>()
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(429);
        var group = app.MapGroup("/v1/memberships")
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.TenantMutationRateLimit)
            .DescribeTenantHeader().DescribeExpectedVersion();
        group.MapPatch("/{membershipId:guid}", ChangeRoleAsync)
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.MembershipWrite))
            .WithMetadata(new RequestSizeLimitAttribute(4096))
            .Produces<ChangeMembershipRoleResponse>().DescribeVersionResponse("200")
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409)
            .ProducesProblem(412).Produces(413).Produces(415).ProducesProblem(428).ProducesProblem(429);
        group.MapDelete("/{membershipId:guid}", RemoveAsync)
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.UserDelete))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409)
            .ProducesProblem(412).ProducesProblem(428).ProducesProblem(429);
        group.MapDelete("/{membershipId:guid}/self", LeaveAsync)
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.UserDelete))
            .WithSummary("Remove the caller's administrator membership")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409)
            .ProducesProblem(412).ProducesProblem(428).ProducesProblem(429);
    }

    private static async Task<IResult> ListAsync(HttpContext context, IMembershipReader reader, CancellationToken token)
    {
        if (!context.Request.Query.TryGetValue("userId", out var values))
            return await Page<MembershipDetails, MembershipResponse>(context, (id, after, size) => reader.MembershipsAsync(id, after, size, token), membership => membership.ToResponse());

        context.Response.Headers.CacheControl = "no-store";
        if (values.Count is < 1 or > 25 || context.Request.Query.ContainsKey("cursor") || context.Request.Query.ContainsKey("pageSize"))
            return ApiProblems.Create(400, "invalid-user-ids", "Supply between 1 and 25 user IDs without pagination");

        var ids = new List<Guid>(values.Count);
        foreach (var value in values)
        {
            if (!Guid.TryParse(value, out var id) || id == Guid.Empty)
                return ApiProblems.Create(400, "invalid-user-ids", "Supply between 1 and 25 valid user IDs");
            ids.Add(id);
        }

        var memberships = await reader.MembershipsForUsersAsync(Tenant(context), ids, token);
        return Results.Ok(new PageResponse<MembershipResponse>([.. memberships.Select(membership => membership.ToResponse())], null));
    }

    private static async Task<IResult> ChangeRoleAsync(HttpContext context, Guid membershipId, ChangeMembershipRoleRequest request,
        ChangeMembershipRoleService service, CancellationToken cancellationToken)
    {
        if (!TryVersion(context, out var version, out var error))
            return error!;

        if (membershipId == Guid.Empty || string.IsNullOrWhiteSpace(request.RoleCode) || !DefaultRolePermissions.Catalog.ContainsKey(request.RoleCode))
            return ApiProblems.Create(400, "invalid-role", "Invalid membership role");

        var result = await service.ChangeAsync(new ChangeMembershipRoleInput(Issuer(context), Subject(context), Tenant(context),
            membershipId, request.RoleCode, version, Correlation(context)), cancellationToken);
        return result.Status switch
        {
            MembershipRoleChangeStatus.Updated or MembershipRoleChangeStatus.Unchanged => Versioned(context, result.Version!.Value, new ChangeMembershipRoleResponse(result.Version.Value)),
            MembershipRoleChangeStatus.Inaccessible => ApiProblems.Inaccessible(),
            MembershipRoleChangeStatus.Forbidden => ApiProblems.Create(403, "forbidden", "Insufficient permission"),
            MembershipRoleChangeStatus.PreconditionFailed => PreconditionFailed(),
            MembershipRoleChangeStatus.OwnerRoleReserved or MembershipRoleChangeStatus.OwnerMembershipProtected => ApiProblems.Create(409, "owner-role-protected", "Owner role cannot be changed directly"),
            _ => throw new InvalidOperationException("Unknown membership role result.")
        };
    }

    private static async Task<IResult> RemoveAsync(HttpContext context, Guid membershipId,
        RemoveMembershipService service, CancellationToken cancellationToken) =>
        await RemoveCoreAsync(context, membershipId, service, false, cancellationToken);

    private static async Task<IResult> LeaveAsync(HttpContext context, Guid membershipId,
        RemoveMembershipService service, CancellationToken cancellationToken) =>
        await RemoveCoreAsync(context, membershipId, service, true, cancellationToken);

    private static async Task<IResult> RemoveCoreAsync(HttpContext context, Guid membershipId,
        RemoveMembershipService service, bool selfOnly, CancellationToken cancellationToken)
    {
        if (!TryVersion(context, out var version, out var error))
            return error!;

        if (membershipId == Guid.Empty)
            return ApiProblems.Create(400, "invalid-membership", "Invalid membership");

        var input = new RemoveMembershipInput(Issuer(context), Subject(context), Tenant(context),
            membershipId, version, Correlation(context));
        var result = selfOnly ? await service.LeaveAsync(input, cancellationToken) : await service.RemoveAsync(input, cancellationToken);
        return result switch
        {
            MembershipRemovalStatus.Removed => Results.NoContent(),
            MembershipRemovalStatus.Inaccessible => ApiProblems.Inaccessible(),
            MembershipRemovalStatus.Forbidden => ApiProblems.Create(403, "forbidden", "Insufficient permission"),
            MembershipRemovalStatus.PreconditionFailed => PreconditionFailed(),
            MembershipRemovalStatus.OwnerRemovalProhibited => ApiProblems.Create(409, "membership-protected", "Membership cannot be removed"),
            _ => throw new InvalidOperationException("Unknown membership removal result.")
        };
    }
}
