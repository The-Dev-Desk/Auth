using Identity.Api.Http;
using Identity.Api.Security;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Identity;
using Identity.Auth0;
using Identity.Contracts.V1.Invitations;

namespace Identity.Api.Features.Invitations.Accept;

/// <summary>Handles acceptance of an invitation by its recipient.</summary>
internal static class AcceptInvitationEndpoint
{
    /// <summary>Accepts an invitation and translates its outcome into an HTTP response.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <param name="request">The invitation token supplied by the recipient.</param>
    /// <param name="service">The application service that performs acceptance.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The HTTP result for the acceptance outcome.</returns>
    internal static async Task<IResult> AcceptAsync(HttpContext context, AcceptInvitationRequest request,
        AcceptInvitationService service, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (context.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("Iam:EnterpriseSsoEnabled") &&
            !context.RequestServices.GetRequiredService<Auth0StepUpEvidence>().IsAllowedHuman(context.User))
            return ApiProblems.Create(403, "invalid-client", "The client is not permitted");

        try
        {
            var result = await service.AcceptAsync(TenantHttp.Issuer(context), TenantHttp.Subject(context),
                request.Token, TenantHttp.Correlation(context), TenantMfa.IsSatisfied(context), cancellationToken);
            return result.Status switch
            {
                InvitationAcceptanceStatus.Accepted or InvitationAcceptanceStatus.Replayed => Results.Ok(new AcceptInvitationResponse(
                    result.OrganizationId!.Value, result.UserId!.Value, result.Status == InvitationAcceptanceStatus.Replayed)),
                InvitationAcceptanceStatus.InvalidOrExpired => ApiProblems.Inaccessible(),
                InvitationAcceptanceStatus.AlreadyMember => ApiProblems.Create(409, "already-member", "Identity is already a member"),
                InvitationAcceptanceStatus.IdentityConflict => ApiProblems.Create(409, "identity-conflict", "Retry invitation acceptance"),
                InvitationAcceptanceStatus.EmailAlreadyRegistered => ApiProblems.Create(409, "email-already-registered", "Email already registered"),
                InvitationAcceptanceStatus.MfaRequired => TenantMfa.Required(),
                _ => throw new InvalidOperationException("Unknown invitation acceptance result.")
            };
        }
        catch (IdentityNotVerifiedException)
        {
            return ApiProblems.Create(403, "identity-not-verified", "Verified email required");
        }
        catch (IdentityProviderUnavailableException)
        {
            context.Response.Headers.RetryAfter = "30";
            return ApiProblems.Create(503, "identity-provider-unavailable", "Identity provider unavailable");
        }
    }
}
