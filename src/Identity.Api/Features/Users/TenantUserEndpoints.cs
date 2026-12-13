using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Api.Security;
using Identity.Application.Features.Users;
using Identity.Application.Features.Users.Update;
using Identity.Contracts.V1.Pagination;
using Identity.Contracts.V1.Users;
using Identity.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static Identity.Api.Http.TenantHttp;

namespace Identity.Api.Features.Users;

/// <summary>Defines tenant user read and update endpoint mappings.</summary>
internal static class TenantUserEndpoints
{
    /// <summary>Maps tenant user read and mutation endpoints.</summary>
    /// <param name="app">The application on which to map the endpoints.</param>
    public static void MapTenantUsers(this WebApplication app)
    {
        var group = app.MapGroup("/v1")
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.OnboardingRateLimit);
        group.MapGet("/users", UsersAsync).AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.UserRead))
            .DescribeTenantHeader().DescribePagination().Produces<PageResponse<TenantUserResponse>>()
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(429);
        group.MapGet("/users/{userId:guid}", UserAsync).AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.UserRead))
            .DescribeTenantHeader().Produces<TenantUserResponse>().DescribeVersionResponse("200")
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(429);
        app.MapPatch("/v1/users/{userId:guid}", UpdateUserAsync)
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.TenantMutationRateLimit)
            .AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.UserWrite))
            .WithMetadata(new RequestSizeLimitAttribute(4096))
            .DescribeTenantHeader().DescribeExpectedVersion().Produces<TenantUserResponse>().DescribeVersionResponse("200")
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404)
            .ProducesProblem(412).Produces(413).Produces(415).ProducesProblem(428).ProducesProblem(429);
    }

    private static Task<IResult> UsersAsync(HttpContext context, ITenantUserReader reader, CancellationToken token) =>
        Page<TenantUserDetails, TenantUserResponse>(context, (id, after, size) => reader.UsersAsync(id, after, size, token), user => user.ToResponse());

    private static async Task<IResult> UserAsync(HttpContext context, Guid userId, ITenantUserReader reader, CancellationToken token)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (userId == Guid.Empty)
            return ApiProblems.Inaccessible();

        var user = await reader.UserAsync(Tenant(context), userId, token);
        return user is null ? ApiProblems.Inaccessible() : Versioned(context, user.Version, user.ToResponse());
    }

    private static async Task<IResult> UpdateUserAsync(HttpContext context, Guid userId, UpdateTenantUserRequest request,
        UpdateTenantUserService service, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (!TryVersion(context, out var version, out var error))
            return error!;

        if (userId == Guid.Empty || !TenantUserDisplayNameRules.IsValid(request.DisplayName))
            return ApiProblems.Create(400, "invalid-user-profile", "Invalid user profile");

        var result = await service.UpdateAsync(Issuer(context), Subject(context), Tenant(context), userId,
            request.DisplayName, version, Correlation(context), cancellationToken);
        return result.Status switch
        {
            TenantUserUpdateStatus.Updated or TenantUserUpdateStatus.Unchanged => Versioned(context, result.User!.Version, result.User.ToResponse()),
            TenantUserUpdateStatus.Inaccessible => ApiProblems.Inaccessible(),
            TenantUserUpdateStatus.Forbidden => ApiProblems.Create(403, "forbidden", "Insufficient permission"),
            TenantUserUpdateStatus.PreconditionFailed => PreconditionFailed(),
            _ => throw new InvalidOperationException("Unknown user update result.")
        };
    }
}
