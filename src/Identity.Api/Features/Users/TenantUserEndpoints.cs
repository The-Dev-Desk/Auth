using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Api.Security;
using Identity.Application.Features.Users;
using Identity.Contracts.V1.Pagination;
using Identity.Contracts.V1.Users;
using Identity.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using static Identity.Api.Http.TenantHttp;

namespace Identity.Api.Features.Users;

/// <summary>Defines tenant user read endpoint mappings.</summary>
internal static class TenantUserEndpoints
{
    /// <summary>Maps tenant user read endpoints.</summary>
    /// <param name="app">The application on which to map the endpoints.</param>
    public static void MapTenantUsers(this WebApplication app)
    {
        var group = app.MapGroup("/v1")
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme })
            .RequireRateLimiting(IamHosting.OnboardingRateLimit);
        group.MapGet("/users", UsersAsync).AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.UserRead))
            .DescribeTenantHeader().DescribePagination("email").Produces<PageResponse<TenantUserResponse>>()
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(429);
        group.MapGet("/users/{userId:guid}", UserAsync).AddEndpointFilter(new TenantAuthorizationFilter(PermissionCodes.Tenant.UserRead))
            .DescribeTenantHeader().Produces<TenantUserResponse>().DescribeVersionResponse("200")
            .ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(429);
    }

    private static async Task<IResult> UsersAsync(HttpContext context, ITenantUserReader reader, CancellationToken token)
    {
        var sort = context.Request.Query["sort"];
        if (sort.Count == 0 && !context.Request.Query.ContainsKey("search"))
            return await Page<TenantUserDetails, TenantUserResponse>(context, (id, after, size) => reader.UsersAsync(id, after, size, token), user => user.ToResponse());

        context.Response.Headers.CacheControl = "no-store";
        if (sort.Count != 1 || sort[0] != "email" ||
            !AlphabeticalPagination.TryParse(context, "users", out var search, out var position, out var size))
            return ApiProblems.Create(400, "invalid-pagination", "Invalid pagination");

        var result = await reader.SearchUsersAsync(Tenant(context), search, position, size, token);
        return Results.Ok(new PageResponse<TenantUserResponse>([.. result.Items.Select(user => user.ToResponse())],
            AlphabeticalPagination.Encode("users", search, result.Next)));
    }

    private static async Task<IResult> UserAsync(HttpContext context, Guid userId, ITenantUserReader reader, CancellationToken token)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (userId == Guid.Empty)
            return ApiProblems.Inaccessible();

        var user = await reader.UserAsync(Tenant(context), userId, token);
        return user is null ? ApiProblems.Inaccessible() : TenantUserVersioned(context, user);
    }

    private static IResult TenantUserVersioned(HttpContext context, TenantUserDetails user)
    {
        context.Response.Headers.ETag = $"\"{TenantUserRepresentationTag.Create(user)}\"";
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(user.ToResponse());
    }

}
