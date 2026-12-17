using Identity.Api.Hosting;
using Identity.Api.Http;
using Identity.Application.Features.Invitations.Accept;
using Identity.Contracts.V1.Organizations;

namespace Identity.Api.Features.Organizations;

/// <summary>Provides sign-in routing for an organization's active SSO connection.</summary>
internal static class SsoLoginEndpoint
{
    /// <summary>Maps the anonymous, rate-limited SSO routing endpoint.</summary>
    /// <param name="app">The application on which to map the endpoint.</param>
    public static void MapSsoLogin(this WebApplication app) =>
        app.MapGet("/v1/sso/{organizationId:guid}", ResolveAsync)
            .RequireRateLimiting(IamHosting.OnboardingRateLimit)
            .WithSummary("Resolve an organization's SSO sign-in connection")
            .Produces<SsoLoginResponse>().ProducesProblem(404).ProducesProblem(429);

    private static async Task<IResult> ResolveAsync(HttpContext context, Guid organizationId,
        IInvitationConnectionLookup lookup, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var binding = await lookup.FindAsync(organizationId, cancellationToken);
        return binding is null ? ApiProblems.Inaccessible() : Results.Ok(new SsoLoginResponse(binding.Name));
    }
}
