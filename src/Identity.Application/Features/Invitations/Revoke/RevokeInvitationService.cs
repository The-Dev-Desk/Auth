using Identity.Application.Validation;
using Identity.Domain;

namespace Identity.Application.Features.Invitations.Revoke;

/// <summary>Coordinates invitation revocation.</summary>
/// <param name="store">The store that starts revocation transactions.</param>
/// <param name="timeProvider">The clock used to evaluate expiration.</param>
public sealed class RevokeInvitationService(IInvitationRevocationStore store, TimeProvider timeProvider)
{
    /// <summary>Requests revocation of an invitation.</summary>
    /// <param name="issuer">The actor's identity provider issuer.</param>
    /// <param name="subject">The actor's provider-issued subject.</param>
    /// <param name="organizationId">The organization issuing the invitation.</param>
    /// <param name="invitationId">The invitation to revoke.</param>
    /// <param name="expectedVersion">The expected invitation version.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The revocation result.</returns>
    public Task<InvitationRevocationResult> RevokeAsync(string issuer, string subject, Guid organizationId, Guid invitationId,
        long expectedVersion, string correlationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("The organization ID must not be empty.", nameof(organizationId));
        }

        if (invitationId == Guid.Empty)
        {
            throw new ArgumentException("The invitation ID must not be empty.", nameof(invitationId));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(expectedVersion);

        RequestIdentifierValidation.ValidateCorrelationId(correlationId);

        return RevokeValidatedAsync(issuer, subject, organizationId, invitationId, expectedVersion, correlationId, cancellationToken);
    }

    private async Task<InvitationRevocationResult> RevokeValidatedAsync(string issuer, string subject, Guid organizationId,
        Guid invitationId, long expectedVersion, string correlationId, CancellationToken cancellationToken)
    {
        await using var transaction = await store.BeginAsync(cancellationToken);
        var actor = await transaction.FindActorAsync(issuer, subject, organizationId, cancellationToken);

        if (actor is null)
            return new(InvitationRevocationStatus.Inaccessible);

        if (!actor.Permissions.Contains(PermissionCodes.Tenant.InvitationWrite, StringComparer.Ordinal))
            return new(InvitationRevocationStatus.Forbidden);

        var state = await transaction.ReadAsync(organizationId, invitationId, cancellationToken);

        if (state is null)
            return new(InvitationRevocationStatus.Inaccessible);

        if (state.Version != expectedVersion)
            return new(InvitationRevocationStatus.PreconditionFailed);

        if (state.Status == "revoked")
            return new(InvitationRevocationStatus.AlreadyRevoked, state.Version);

        var now = timeProvider.GetUtcNow();

        if (state.Status != "pending" || state.ExpiresAt <= now)
            return new(InvitationRevocationStatus.NotPending);

        var version = checked(state.Version + 1);
        await transaction.CompleteAsync(state, actor.UserId, now, correlationId, cancellationToken);
        return new(InvitationRevocationStatus.Revoked, version);
    }
}
