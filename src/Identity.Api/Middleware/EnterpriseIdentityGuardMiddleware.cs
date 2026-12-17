using Identity.Api.Http;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Sso;
using Identity.Application.Identity;
using Identity.Auth0;

namespace Identity.Api.Middleware;

/// <summary>Revalidates registered enterprise identities against their active connection.</summary>
internal sealed class EnterpriseIdentityGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IEnterpriseIdentityAccess access, IIdentityProvider identities,
        IEnterpriseConnectionDomains domains, OnboardingConnectionPolicy databaseConnection, Auth0StepUpEvidence allowedClients)
    {
        if (context.User.Identity?.IsAuthenticated != true ||
            !context.Request.Path.StartsWithSegments("/v1"))
        {
            await next(context);
            return;
        }

        if (!allowedClients.IsAllowedHuman(context.User))
        {
            await ApiProblems.Create(403, "invalid-client", "The client is not permitted").ExecuteAsync(context);
            return;
        }

        var issuer = TenantHttp.Issuer(context);
        var subject = TenantHttp.Subject(context);
        if (!await access.IsRegisteredAsync(issuer, subject, context.RequestAborted))
        {
            await next(context);
            return;
        }

        try
        {
            var profile = await identities.GetProfileAsync(issuer, subject, context.RequestAborted);
            if (!string.Equals(profile.Issuer, issuer, StringComparison.Ordinal) ||
                !string.Equals(profile.Subject, subject, StringComparison.Ordinal))
                throw new IdentityProviderUnavailableException("The identity provider returned an invalid identity.");
            if (databaseConnection.IsAllowed(profile))
            {
                await next(context);
                return;
            }
            if (!profile.EmailVerified || string.IsNullOrWhiteSpace(profile.Connection))
            {
                await Deny(context);
                return;
            }
            var binding = await access.FindActiveConnectionAsync(issuer, subject, profile.Connection, context.RequestAborted);
            if (binding is null || !await domains.IsEmailDomainAllowedAsync(binding, profile.Email, context.RequestAborted))
            {
                await Deny(context);
                return;
            }
        }
        catch (IdentityProviderUnavailableException)
        {
            context.Response.Headers.RetryAfter = "30";
            await ApiProblems.Create(503, "identity-provider-unavailable", "Identity provider unavailable").ExecuteAsync(context);
            return;
        }

        await next(context);
    }

    private static Task Deny(HttpContext context) =>
        ApiProblems.Create(403, "sso-identity-unavailable", "Your SSO identity is not available").ExecuteAsync(context);
}
