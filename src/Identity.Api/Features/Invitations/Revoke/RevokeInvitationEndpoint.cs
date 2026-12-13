using Identity.Api.Http;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Contracts.V1.Invitations;

namespace Identity.Api.Features.Invitations.Revoke;

/// <summary>Handles revocation of tenant invitations.</summary>
internal static class RevokeInvitationEndpoint
{
    /// <summary>Revokes an invitation and translates its outcome into an HTTP response.</summary>
    /// <param name="context">The current HTTP request context.</param>
    /// <param name="invitationId">The ID of the invitation to revoke.</param>
    /// <param name="service">The application service that revokes invitations.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The HTTP result for the revocation outcome.</returns>
    internal static async Task<IResult> RevokeAsync(HttpContext context, Guid invitationId, RevokeInvitationService service, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (invitationId == Guid.Empty)
            return ApiProblems.Inaccessible();

        if (!TenantHttp.TryVersion(context, out var version, out var error))
            return error!;

        var result = await service.RevokeAsync(TenantHttp.Issuer(context), TenantHttp.Subject(context),
            TenantHttp.Tenant(context), invitationId, version, TenantHttp.Correlation(context), cancellationToken);
        return result.Status switch
        {
            InvitationRevocationStatus.Revoked or InvitationRevocationStatus.AlreadyRevoked => TenantHttp.Versioned(context,
                result.Version!.Value, new RevokeInvitationResponse(result.Version.Value, result.Status == InvitationRevocationStatus.AlreadyRevoked)),
            InvitationRevocationStatus.Inaccessible => ApiProblems.Inaccessible(),
            InvitationRevocationStatus.Forbidden => ApiProblems.Create(403, "forbidden", "Insufficient permission"),
            InvitationRevocationStatus.PreconditionFailed => TenantHttp.PreconditionFailed(),
            InvitationRevocationStatus.NotPending => ApiProblems.Create(409, "invitation-not-pending", "Invitation cannot be revoked"),
            _ => throw new InvalidOperationException("Unknown invitation revocation result.")
        };
    }
}
