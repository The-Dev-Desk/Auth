using Identity.Api.Http;
using Identity.Auth0;

namespace Identity.Api.Security;

/// <summary>Evaluates tenant MFA evidence and creates the corresponding required response.</summary>
internal static class TenantMfa
{
    /// <summary>Checks whether the current user has recent strong authentication evidence.</summary>
    /// <param name="context">The current HTTP context.</param>
    /// <returns><see langword="true"/> if the evidence satisfies the tenant MFA policy; otherwise, <see langword="false"/>.</returns>
    public static bool IsSatisfied(HttpContext context)
    {
        var verifier = context.RequestServices.GetRequiredService<Auth0StepUpEvidence>();
        return context.RequestServices.GetRequiredService<IConfiguration>().GetValue("Iam:TenantMfaRequired", true)
            ? verifier.HasRecentStrongAuthentication(context.User)
            : verifier.IsAllowedHuman(context.User);
    }

    /// <summary>Creates the response returned when tenant MFA is required.</summary>
    /// <returns>A forbidden problem response indicating that MFA is required.</returns>
    public static IResult Required() => ApiProblems.Create(403, "mfa-required", "Multi-factor authentication required");
}
