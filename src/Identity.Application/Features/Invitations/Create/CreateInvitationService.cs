using System.Net.Mail;
using Identity.Application.Authorization;
using Identity.Application.Validation;
using Identity.Domain;

namespace Identity.Application.Features.Invitations.Create;

/// <summary>Validates invitation creation requests before passing them to the store.</summary>
/// <param name="store">The store that creates invitations.</param>
/// <param name="timeProvider">The clock used to validate expiration.</param>
public sealed class CreateInvitationService(IInvitationCreationStore store, TimeProvider timeProvider)
{
    /// <summary>Creates or replays an invitation request.</summary>
    /// <param name="input">The invitation creation request.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The creation result.</returns>
    public Task<InvitationCreationResult> CreateAsync(CreateInvitationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var (issuer, subject, organizationId, email, role, expiresAt, idempotencyKey, correlationId) = input;
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ValidateInvitation(organizationId, email, role, expiresAt, idempotencyKey);
        RequestIdentifierValidation.ValidateCorrelationId(correlationId);

        var normalizedInput = input with { ExpiresAt = expiresAt.ToUniversalTime() };
        var normalizedEmail = email.ToUpperInvariant();
        var preflight = store.BeginAsync(normalizedInput, normalizedEmail, cancellationToken);
        return CreateValidatedAsync(normalizedInput, normalizedEmail, preflight, cancellationToken);
    }

    private void ValidateInvitation(Guid organizationId, string email, string role, DateTimeOffset expiresAt, string idempotencyKey)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("The organization ID must not be empty.", nameof(organizationId));
        }

        if (string.IsNullOrWhiteSpace(email) || email.Length > 320 || !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(address.Address, email, StringComparison.Ordinal) || email.Any(char.IsControl))
        {
            throw new ArgumentException("The invitation email is invalid.", nameof(email));
        }

        if (string.IsNullOrWhiteSpace(role) || !DefaultRolePermissions.Catalog.ContainsKey(role) || role == RoleCodes.Owner)
        {
            throw new ArgumentException("The invitation role is invalid.", nameof(role));
        }

        var now = timeProvider.GetUtcNow();

        if (expiresAt <= now || expiresAt > now.AddDays(7))
        {
            throw new ArgumentOutOfRangeException(nameof(expiresAt));
        }

        if (!RequestIdentifierValidation.IsValidIdempotencyKey(idempotencyKey))
        {
            throw new ArgumentException("The idempotency key is invalid.", nameof(idempotencyKey));
        }
    }

    private async Task<InvitationCreationResult> CreateValidatedAsync(CreateInvitationInput input, string normalizedEmail,
        Task<IInvitationCreationTransaction> preflight, CancellationToken cancellationToken)
    {
        await using (var transaction = await preflight)
        {
            var (_, result) = await CheckAsync(transaction, input, cancellationToken);

            if (result is not null)
                return result;

            if (await transaction.IsActiveMemberAsync(cancellationToken))
                return new(InvitationCreationStatus.AlreadyMember);
        }

        var material = await store.PrepareAsync(input.OrganizationId, cancellationToken);
        await using var finalTransaction = await store.BeginAsync(input, normalizedEmail, cancellationToken);
        var (actor, finalResult) = await CheckAsync(finalTransaction, input, cancellationToken);

        if (finalResult is not null)
            return finalResult;

        if (actor is null)
            throw new InvalidOperationException("The authorized invitation actor is missing.");

        if (await finalTransaction.IsActiveMemberAsync(cancellationToken))
            return new(InvitationCreationStatus.AlreadyMember);

        if (await finalTransaction.ExpireAndCheckPendingAsync(cancellationToken))
            return new(InvitationCreationStatus.AlreadyPending);

        return await finalTransaction.CompleteAsync(actor.UserId, material, cancellationToken);
    }

    private async Task<(TenantActor? Actor, InvitationCreationResult? Result)> CheckAsync(
        IInvitationCreationTransaction transaction, CreateInvitationInput input, CancellationToken cancellationToken)
    {
        var actor = await transaction.FindActorAsync(cancellationToken);

        if (actor is null)
            return (null, new(InvitationCreationStatus.Inaccessible));

        if (!actor.Permissions.Contains(PermissionCodes.Tenant.InvitationWrite, StringComparer.Ordinal))
            return (null, new(InvitationCreationStatus.Forbidden));

        var grants = await transaction.ReadRolePermissionsAsync(cancellationToken);

        if (!PermissionDelegation.CanAssignRole(input.Role, actor.Permissions, grants))
            return (null, new(InvitationCreationStatus.Forbidden));

        if (input.ExpiresAt <= timeProvider.GetUtcNow())
            return (null, new(InvitationCreationStatus.InvalidExpiration));

        return (actor, await transaction.FindExistingAsync(cancellationToken));
    }
}
