using Identity.Application.Authorization;
using Identity.Application.Validation;
using Identity.Domain;

namespace Identity.Application.Features.Invitations.Resend;

/// <summary>Authorizes and coordinates safe, idempotent invitation redelivery.</summary>
/// <param name="store">The transactional resend store.</param>
/// <param name="timeProvider">The clock used for expiry and throttling.</param>
public sealed class ResendInvitationService(IInvitationResendStore store, TimeProvider timeProvider)
{
    /// <summary>Queues a replacement invitation link for an unexpired pending invitation.</summary>
    /// <param name="input">The authenticated request.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The resend outcome.</returns>
    public async Task<InvitationResendResult> ResendAsync(InvitationResendInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Subject);
        if (input.OrganizationId == Guid.Empty || input.InvitationId == Guid.Empty || input.ExpectedVersion < 0 ||
            !RequestIdentifierValidation.IsValidIdempotencyKey(input.IdempotencyKey))
            throw new ArgumentException("The invitation resend request is invalid.", nameof(input));
        RequestIdentifierValidation.ValidateCorrelationId(input.CorrelationId);

        await using (var preflight = await store.BeginAsync(input, cancellationToken))
        {
            var (_, rejection) = await CheckAsync(preflight, timeProvider.GetUtcNow(), cancellationToken);
            if (rejection is not null)
                return rejection;
        }

        var material = await store.PrepareAsync(input.OrganizationId, input.InvitationId, cancellationToken);
        await using var transaction = await store.BeginAsync(input, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var (actor, finalRejection) = await CheckAsync(transaction, now, cancellationToken);
        if (finalRejection is not null)
            return finalRejection;
        if (actor is null)
            throw new InvalidOperationException("The authorized invitation actor is missing.");

        return await transaction.CompleteAsync(actor.UserId, material, now, cancellationToken);
    }

    private async Task<(TenantActor? Actor, InvitationResendResult? Rejection)> CheckAsync(
        IInvitationResendTransaction transaction, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var actor = await transaction.FindActorAsync(cancellationToken);
        if (actor is null)
            return (null, new(InvitationResendStatus.Inaccessible));
        if (!actor.Permissions.Contains(PermissionCodes.Tenant.InvitationWrite, StringComparer.Ordinal))
            return (null, new(InvitationResendStatus.Forbidden));
        var existing = await transaction.FindExistingAsync(cancellationToken);
        if (existing is not null)
            return (actor, existing);
        return (actor, await transaction.CheckAsync(actor, now, cancellationToken));
    }
}
