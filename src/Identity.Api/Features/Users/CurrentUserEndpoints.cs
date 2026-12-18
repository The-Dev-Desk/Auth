using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Api.Middleware;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Features.Organizations.Recovery;
using Identity.Application.Features.Users.Current;
using Identity.Application.Identity;
using Identity.Contracts.V1.Organizations;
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
        group.MapPost("/registration", RegisterAsync)
            .RequireRateLimiting(IamHosting.OnboardingRateLimit)
            .WithSummary("Create or retrieve the verified current account")
            .Produces<CurrentUserResponse>().ProducesProblem(400).Produces(401).ProducesProblem(403).ProducesProblem(409)
            .ProducesProblem(429).ProducesProblem(503);
        group.MapGet("/display-name", GetDisplayNameAsync)
            .RequireRateLimiting(IamHosting.OnboardingRateLimit)
            .WithSummary("Get the current user's display name")
            .Produces<DisplayNameResponse>().ProducesProblem(400).Produces(401).ProducesProblem(404).ProducesProblem(429).ProducesProblem(503);
        group.MapPut("/display-name", UpdateDisplayNameAsync)
            .RequireRateLimiting(IamHosting.OnboardingRateLimit)
            .WithSummary("Update the current user's display name")
            .Produces<DisplayNameResponse>().ProducesProblem(400).Produces(401).ProducesProblem(404).ProducesProblem(413)
            .ProducesProblem(415).ProducesProblem(429).ProducesProblem(503);
        group.MapGet("/organizations", OrganizationsAsync).DescribePagination("name")
            .Produces<CurrentUserOrganizationsResponse>().ProducesProblem(400).Produces(401).ProducesProblem(404);
        group.MapGet("/organizations/{organizationId:guid}", OrganizationAsync)
            .WithSummary("Find an organization accessible to the current user")
            .Produces<CurrentUserOrganization>().ProducesProblem(400).Produces(401).ProducesProblem(404);
        group.MapGet("/archived-organizations", ArchivedOrganizationsAsync).DescribePagination()
            .WithSummary("List archived organizations owned by the current user")
            .Produces<ArchivedOrganizationsResponse>().ProducesProblem(400).Produces(401).ProducesProblem(404);
    }

    private static async Task<IResult> GetDisplayNameAsync(HttpContext context, ICurrentUserStore store,
        IConfiguration configuration, CancellationToken cancellationToken)
    {
        return await AccessDisplayNameAsync(context, store, configuration, null, cancellationToken);
    }

    private static async Task<IResult> UpdateDisplayNameAsync(HttpContext context, UpdateDisplayNameRequest request,
        ICurrentUserStore store, IConfiguration configuration, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var name = request.DisplayName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100 || name.Any(char.IsControl))
            return ApiProblems.Create(400, "invalid-display-name", "Enter a display name of 1 to 100 characters without control characters");
        return await AccessDisplayNameAsync(context, store, configuration, name, cancellationToken);
    }

    private static async Task<IResult> AccessDisplayNameAsync(HttpContext context, ICurrentUserStore store,
        IConfiguration configuration, string? displayName, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!configuration.GetValue<bool>("Iam:DisplayNameEnabled"))
            return ApiProblems.Create(503, "display-name-unavailable", "Display name settings are unavailable");
        var issuer = context.User.FindFirst("iss")!.Value;
        var subject = context.User.FindFirst("sub")!.Value;
        if (await store.FindAsync(issuer, subject, cancellationToken) is null)
            return NotFound();
        try
        {
            var provider = context.RequestServices.GetRequiredService<IDisplayNameProvider>();
            if (displayName is not null)
            {
                await provider.SetDisplayNameAsync(issuer, subject, displayName, cancellationToken);
                return Results.Ok(new DisplayNameResponse(displayName));
            }
            return Results.Ok(new DisplayNameResponse(await provider.GetDisplayNameAsync(issuer, subject, cancellationToken)));
        }
        catch (IdentityProviderUnavailableException)
        {
            context.Response.Headers.RetryAfter = "30";
            return ApiProblems.Create(503, "identity-provider-unavailable", "Identity provider unavailable");
        }
    }

    private static async Task<IResult> RegisterAsync(HttpContext context, AccountRegistrationService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            var user = await service.RegisterAsync(context.User.FindFirst("iss")!.Value,
                context.User.FindFirst("sub")!.Value, (string)context.Items[RequestContextMiddleware.CorrelationItemKey]!,
                cancellationToken);
            return Results.Ok(user.ToResponse());
        }
        catch (IdentityNotVerifiedException)
        {
            return ApiProblems.Create(403, "identity-not-verified", "Verified email required");
        }
        catch (InvitationRequiredException)
        {
            return ApiProblems.Create(403, "invitation-required", "An invitation is required");
        }
        catch (IdentityAlreadyRegisteredException)
        {
            return ApiProblems.Create(409, "identity-already-registered", "Identity already registered");
        }
        catch (EmailAlreadyRegisteredException)
        {
            return ApiProblems.Create(409, "email-already-registered", "Email already registered");
        }
        catch (OrganizationCreationAttemptException)
        {
            return ApiProblems.Create(409, "organization-attempt-pending", "Organization setup is in progress");
        }
        catch (IdentityProviderUnavailableException)
        {
            context.Response.Headers.RetryAfter = "30";
            return ApiProblems.Create(503, "identity-provider-unavailable", "Identity provider unavailable");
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
