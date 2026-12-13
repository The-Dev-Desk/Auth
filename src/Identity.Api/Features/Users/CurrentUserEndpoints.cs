using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Application.Features.Users.Current;
using Identity.Contracts.V1.Users;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Identity.Api.Features.Users;

/// <summary>Defines endpoints for reading the current user's profile and organizations.</summary>
internal static class CurrentUserEndpoints
{
    /// <summary>Maps endpoints for the current user and their organizations.</summary>
    /// <param name="app">The application on which to map the endpoints.</param>
    public static void MapCurrentUser(this WebApplication app)
    {
        var group = app.MapGroup("/v1/me")
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme });
        group.MapGet("", GetAsync).Produces<CurrentUserResponse>().ProducesProblem(400).Produces(401).ProducesProblem(404);
        group.MapGet("/organizations", OrganizationsAsync).DescribePagination()
            .Produces<CurrentUserOrganizationsResponse>().ProducesProblem(400).Produces(401).ProducesProblem(404);
    }

    private static async Task<IResult> GetAsync(HttpContext context, ICurrentUserStore store, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var user = await store.FindAsync(context.User.FindFirst("iss")!.Value, context.User.FindFirst("sub")!.Value, cancellationToken);
        return user is null ? NotFound() : Results.Ok(user.ToResponse());
    }

    private static async Task<IResult> OrganizationsAsync(HttpContext context, ICurrentUserStore store, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (!CursorPagination.TryParse(context, out var after, out var pageSize))
            return InvalidPagination();

        var result = await store.FindOrganizationsAsync(context.User.FindFirst("iss")!.Value, context.User.FindFirst("sub")!.Value,
            after, pageSize, cancellationToken);

        if (result is null)
            return NotFound();

        return Results.Ok(new CurrentUserOrganizationsResponse(
            [.. result.Items.Select(organization => organization.ToResponse())], CursorPagination.Encode(result.NextId)));
    }

    private static IResult NotFound() => Results.Problem(statusCode: 404, type: "urn:identity:errors:user-inaccessible", title: "User not found");

    private static IResult InvalidPagination() => Results.Problem(statusCode: 400, type: "urn:identity:errors:invalid-pagination", title: "Invalid pagination");
}
