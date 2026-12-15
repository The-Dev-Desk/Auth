using Identity.Application.Authorization;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Create;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Identity.Infrastructure.Persistence.Invitations.Create;

/// <summary>Authorizes and persists invitation creation, encrypted delivery material, and idempotent responses atomically.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="transaction">The database transaction owned by this adapter.</param>
/// <param name="timeProvider">The clock used to evaluate expiry and timestamp audit records.</param>
/// <param name="input">The invitation creation request and authenticated principal.</param>
/// <param name="normalizedEmail">The normalized recipient email used for pending-invitation uniqueness.</param>
internal sealed class InvitationCreationTransaction(IdentityDbContext db, IDbContextTransaction transaction, TimeProvider timeProvider,
    CreateInvitationInput input, string normalizedEmail) : IInvitationCreationTransaction
{
    /// <inheritdoc />
    public async Task<TenantActor?> FindActorAsync(CancellationToken cancellationToken)
    {
        var actor = await LockedTenantActor.FindAsync(db, input.Issuer, input.Subject, input.OrganizationId, cancellationToken);
        return actor is null ? null : new TenantActor(actor.UserId, actor.Permissions);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ReadRolePermissionsAsync(CancellationToken cancellationToken) =>
        RolePermissions.LockAndReadAsync(db, input.Role, cancellationToken);

    /// <inheritdoc />
    public async Task<InvitationCreationResult?> FindExistingAsync(CancellationToken cancellationToken)
    {
        var (principalHash, requestHash, operation) = Idempotency();
        var existing = await IdempotencyRecords.FindAsync(db, principalHash, operation, input.IdempotencyKey, cancellationToken);

        if (existing is null)
            return null;

        if (!IdempotencyRecords.MatchesRequest(existing, requestHash))
            return new(InvitationCreationStatus.IdempotencyConflict);

        var replay = IdempotencyRecords.ReadResponse<InvitationMetadata>(existing, "The stored invitation response is invalid.");
        return new(InvitationCreationStatus.Replayed, replay);
    }

    /// <inheritdoc />
    public Task<bool> IsActiveMemberAsync(CancellationToken cancellationToken) =>
        (from membership in db.Set<Membership>().AsNoTracking()
         join user in db.Set<User>().AsNoTracking() on membership.UserId equals user.Id
         where membership.OrganizationId == input.OrganizationId && membership.IsActive && user.NormalizedEmail == normalizedEmail
         select user.Id).AnyAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<bool> ExpireAndCheckPendingAsync(CancellationToken cancellationToken)
    {
        var organizationId = input.OrganizationId;
        var now = timeProvider.GetUtcNow();
        var expiredIds = await db.Set<Invitation>().Where(x => x.OrganizationId == organizationId && x.NormalizedEmail == normalizedEmail &&
            x.Status == "pending" && x.ExpiresAt <= now).Select(x => x.Id).ToArrayAsync(cancellationToken);

        if (expiredIds.Length != 0)
        {
            await db.Set<OutboxSecret>().Where(x => x.OrganizationId == organizationId && expiredIds.Contains(x.InvitationId)).ExecuteDeleteAsync(cancellationToken);
            await db.Set<Invitation>().Where(x => expiredIds.Contains(x.Id)).ExecuteUpdateAsync(set => set
                .SetProperty(x => x.Status, "expired").SetProperty(x => x.Version, x => x.Version + 1), cancellationToken);

            foreach (var expiredId in expiredIds)
                db.Add(AuditRecords.ForSystem(organizationId, "invitation-creation", "invitation.expired", "invitation", expiredId, now, input.CorrelationId));
        }

        return await db.Set<Invitation>().AnyAsync(x => x.OrganizationId == organizationId && x.NormalizedEmail == normalizedEmail && x.Status == "pending", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<InvitationCreationResult> CompleteAsync(Guid actorUserId, PreparedInvitation material, CancellationToken cancellationToken)
    {
        var organizationId = input.OrganizationId;
        var now = timeProvider.GetUtcNow();
        var metadata = new InvitationMetadata(material.InvitationId, input.Email, input.Role, input.ExpiresAt, "pending", 0);
        var (principalHash, requestHash, operation) = Idempotency();
        db.Add(IdempotencyRecords.Create(principalHash, operation, input.IdempotencyKey, requestHash, metadata, now));
        db.Add(new Invitation
        {
            Id = material.InvitationId,
            OrganizationId = organizationId,
            Email = input.Email,
            NormalizedEmail = normalizedEmail,
            RoleCode = input.Role,
            CreatedByUserId = actorUserId,
            TokenHash = material.TokenHash,
            Status = "pending",
            ExpiresAt = input.ExpiresAt
        });
        db.Add(new OutboxSecret
        {
            MessageId = material.MessageId,
            OrganizationId = organizationId,
            InvitationId = material.InvitationId,
            KeyVersion = material.Secret.KeyVersion,
            Nonce = material.Secret.Nonce,
            Ciphertext = material.Secret.Ciphertext,
            Tag = material.Secret.Tag,
            ExpiresAt = input.ExpiresAt
        });
        db.Add(AuditRecords.ForUser(organizationId, actorUserId, "invitation.created", "invitation", material.InvitationId, now, input.CorrelationId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(InvitationCreationStatus.Created, metadata);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => transaction.DisposeAsync();

    private (byte[] PrincipalHash, byte[] RequestHash, string Operation) Idempotency() =>
        (IdempotencyHash.ForPrincipal(input.Issuer, input.Subject),
            IdempotencyRecords.HashJsonRequest(new { normalizedEmail, role = input.Role, expiresAt = input.ExpiresAt }),
            $"invitations.create.v1:{input.OrganizationId:D}");
}
