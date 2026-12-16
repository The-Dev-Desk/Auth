using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Application.Features.Organizations.Recovery;
using Identity.Application.Features.Users.Current;
using Identity.Contracts.V1.Organizations;
using Identity.Contracts.V1.Users;
using Identity.Application.Identity;
using System.Data.Common;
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
        group.MapGet("/organizations", OrganizationsAsync).DescribePagination("name")
            .Produces<CurrentUserOrganizationsResponse>().ProducesProblem(400).Produces(401).ProducesProblem(404);
        group.MapGet("/organizations/{organizationId:guid}", OrganizationAsync)
            .WithSummary("Find an organization accessible to the current user")
            .Produces<CurrentUserOrganization>().ProducesProblem(400).Produces(401).ProducesProblem(404);
        group.MapGet("/archived-organizations", ArchivedOrganizationsAsync).DescribePagination()
            .WithSummary("List archived organizations owned by the current user")
            .Produces<ArchivedOrganizationsResponse>().ProducesProblem(400).Produces(401).ProducesProblem(404);
        group.MapPost("/verification-email", RequestVerificationAsync)
            .WithSummary("Request a verification email for the authenticated identity")
            .WithDescription("Requests a provider job; acceptance does not guarantee delivery.")
            .Produces(StatusCodes.Status202Accepted).ProducesProblem(400).Produces(401).ProducesProblem(429).ProducesProblem(503);
    }

    private static async Task<IResult> RequestVerificationAsync(HttpContext context, IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!configuration.GetValue<bool>("Iam:VerificationEmailResendEnabled"))
        {
            context.Response.Headers.RetryAfter = "600";
            return Results.Problem(statusCode: 503, type: "urn:identity:errors:verification-resend-unavailable", title: "Verification email requests are unavailable");
        }

        var issuer = context.User.FindFirst("iss")!.Value;
        var subject = context.User.FindFirst("sub")!.Value;
        try
        {
            var limiter = context.RequestServices.GetRequiredService<IVerificationResendLimiter>();
            var reservation = await limiter.TryAcquireAsync(issuer, subject, cancellationToken);
            if (!reservation.Allowed)
            {
                context.Response.Headers.RetryAfter = reservation.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Results.Problem(statusCode: 429, type: "urn:identity:errors:rate-limited", title: "Too many requests");
            }

            var provider = context.RequestServices.GetRequiredService<IVerificationEmailProvider>();
            await provider.RequestVerificationAsync(issuer, subject, cancellationToken);
            return Results.Accepted();
        }
        catch (IdentityProviderUnavailableException)
        {
            context.Response.Headers.RetryAfter = "600";
            return Results.Problem(statusCode: 503, type: "urn:identity:errors:identity-provider-unavailable", title: "Identity provider unavailable");
        }
        catch (DbException)
        {
            context.Response.Headers.RetryAfter = "600";
            return Results.Problem(statusCode: 503, type: "urn:identity:errors:verification-resend-unavailable", title: "Verification email requests are unavailable");
        }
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

        var sort = context.Request.Query["sort"];
        if (sort.Count > 0 || context.Request.Query.ContainsKey("search"))
        {
            if (sort.Count != 1 || sort[0] != "name" ||
                !AlphabeticalPagination.TryParse(context, "organizations", out var search, out var position, out var size))
                return InvalidPagination();

            var sorted = await store.SearchOrganizationsAsync(context.User.FindFirst("iss")!.Value, context.User.FindFirst("sub")!.Value,
                search, position, size, cancellationToken);
            return sorted is null ? NotFound() : Results.Ok(new CurrentUserOrganizationsResponse(
                [.. sorted.Items.Select(organization => organization.ToResponse())], AlphabeticalPagination.Encode("organizations", search, sorted.Next)));
        }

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

    private static async Task<IResult> OrganizationAsync(HttpContext context, Guid organizationId, ICurrentUserStore store,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (organizationId == Guid.Empty)
            return ApiProblems.Inaccessible();
        var result = await store.FindOrganizationAsync(context.User.FindFirst("iss")!.Value, context.User.FindFirst("sub")!.Value,
            organizationId, cancellationToken);
        return result is null ? ApiProblems.Inaccessible() : Results.Ok(result.ToResponse());
    }

    private static async Task<IResult> ArchivedOrganizationsAsync(HttpContext context, IOrganizationRecoveryStore store, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!CursorPagination.TryParse(context, out var after, out var pageSize))
            return InvalidPagination();

        var result = await store.ListAsync(context.User.FindFirst("iss")!.Value, context.User.FindFirst("sub")!.Value, after, pageSize, cancellationToken);
        return result is null ? NotFound() : Results.Ok(new ArchivedOrganizationsResponse(
            [.. result.Items.Select(x => new ArchivedOrganizationResponse(x.Id, x.Name, x.Version))], CursorPagination.Encode(result.NextId)));
    }

    private static IResult InvalidPagination() => Results.Problem(statusCode: 400, type: "urn:identity:errors:invalid-pagination", title: "Invalid pagination");
}
