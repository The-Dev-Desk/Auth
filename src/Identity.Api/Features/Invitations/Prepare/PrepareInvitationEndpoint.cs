using Identity.Api.Http;
using Identity.Application.Features.Invitations.Prepare;
using Identity.Contracts.V1.Invitations;

namespace Identity.Api.Features.Invitations.Prepare;

/// <summary>Prepares a validated invitation for authentication.</summary>
internal static class PrepareInvitationEndpoint
{
    /// <summary>Returns authentication guidance without accepting the invitation.</summary>
    /// <param name="context">The HTTP context.</param>
    /// <param name="request">The invitation credential.</param>
    /// <param name="service">The preparation service.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Invitation guidance or an inaccessible-resource response.</returns>
    internal static async Task<IResult> PrepareAsync(HttpContext context, PrepareInvitationRequest request,
        PrepareInvitationService service, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var result = await service.PrepareAsync(request.Token, cancellationToken);
        if (result is null)
            return ApiProblems.Inaccessible();

        var status = result.AccountStatus switch
        {
            InvitationAccountStatus.Existing => "existing",
            InvitationAccountStatus.New => "new",
            InvitationAccountStatus.Unknown => "unknown",
            InvitationAccountStatus.Accepted => "accepted",
            _ => throw new InvalidOperationException("Unknown invitation account status.")
        };
        return Results.Ok(new PrepareInvitationResponse(result.Email, status, result.SsoConnection, result.OrganizationName));
    }
}
