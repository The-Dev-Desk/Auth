using Identity.Application.Validation;
using Identity.Domain;
using Identity.Domain.Organizations;

namespace Identity.Application.Features.Organizations.TransferOwnership;

/// <summary>Validates organization ownership transfer requests.</summary>
/// <param name="store">The store that applies ownership transfers.</param>
public sealed class OwnershipTransferService(IOwnershipTransferStore store)
{
    /// <summary>Requests a transfer of organization ownership.</summary>
    /// <param name="input">The transfer request.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The transfer result.</returns>
    public Task<OwnershipTransferResult> TransferAsync(TransferOwnershipInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var (issuer, subject, organizationId, targetUserId, expectedVersion, reason, correlationId) = input;
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ValidateTransfer(organizationId, targetUserId, expectedVersion, reason);
        RequestIdentifierValidation.ValidateCorrelationId(correlationId);

        return TransferValidatedAsync(input with { Reason = reason.Trim() }, cancellationToken);
    }

    private static void ValidateTransfer(Guid organizationId, Guid targetUserId, long expectedVersion, string reason)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("The organization ID must not be empty.", nameof(organizationId));
        }

        if (targetUserId == Guid.Empty)
        {
            throw new ArgumentException("The target user ID must not be empty.", nameof(targetUserId));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(expectedVersion);

        if (!OwnershipTransferReasonRules.IsValid(reason))
        {
            throw new ArgumentException("The reason must contain 1 to 1000 non-control characters.", nameof(reason));
        }
    }

    private async Task<OwnershipTransferResult> TransferValidatedAsync(TransferOwnershipInput input, CancellationToken cancellationToken)
    {
        var (issuer, subject, organizationId, targetUserId, expectedVersion, reason, correlationId) = input;
        await using var transaction = await store.BeginAsync(cancellationToken);
        var actor = await transaction.FindActorAsync(issuer, subject, organizationId, cancellationToken);

        if (actor is null)
            return new(OwnershipTransferStatus.Inaccessible);

        var state = await transaction.ReadStateAsync(organizationId, actor.UserId, cancellationToken);

        if (state.Organization.OwnerUserId != actor.UserId || state.Owner.RoleCode != RoleCodes.Owner ||
            !actor.Permissions.Contains(PermissionCodes.Tenant.OrganizationWrite, StringComparer.Ordinal))
            return new(OwnershipTransferStatus.Forbidden);

        if (state.OrganizationVersion != expectedVersion)
            return new(OwnershipTransferStatus.PreconditionFailed);

        if (targetUserId == actor.UserId)
            return new(OwnershipTransferStatus.AlreadyOwner);

        var target = await transaction.ReadTargetAsync(organizationId, targetUserId, cancellationToken);

        if (target is null || !target.Membership.IsActive)
            return new(OwnershipTransferStatus.InvalidTarget);

        var decision = state.Organization.EvaluateOwnershipTransfer(state.Owner, targetUserId, target.Membership, true, reason);

        if (decision != OwnershipTransferDecision.Allowed)
            throw new InvalidOperationException("The persisted ownership state is inconsistent.");

        _ = checked(state.OwnerVersion + 1);
        _ = checked(target.Version + 1);
        _ = checked(state.OrganizationVersion + 1);

        var version = await transaction.CompleteAsync(organizationId, actor.UserId, targetUserId, expectedVersion,
            reason, correlationId, cancellationToken);
        return new(OwnershipTransferStatus.Transferred, version);
    }
}
