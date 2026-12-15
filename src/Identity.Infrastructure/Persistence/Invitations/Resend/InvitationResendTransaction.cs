using Identity.Application.Authorization;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Resend;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Identity.Infrastructure.Persistence.Invitations.Resend;

/// <summary>Locks invitation state and atomically rotates its credential and delivery record.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="transaction">The owned database transaction.</param>
/// <param name="input">The authenticated resend request.</param>
internal sealed class InvitationResendTransaction(IdentityDbContext db, IDbContextTransaction transaction,
    InvitationResendInput input) : IInvitationResendTransaction
{
    private Invitation? invitation;

    /// <inheritdoc />
    public async Task<TenantActor?> FindActorAsync(CancellationToken cancellationToken)
    {
        var actor = await LockedTenantActor.FindAsync(db, input.Issuer, input.Subject, input.OrganizationId, cancellationToken);
        return actor is null ? null : new TenantActor(actor.UserId, actor.Permissions);
    }

    /// <inheritdoc />
    public async Task<InvitationResendResult?> FindExistingAsync(CancellationToken cancellationToken)
    {
        var (principalHash, requestHash, operation) = Idempotency();
        var existing = await IdempotencyRecords.FindAsync(db, principalHash, operation, input.IdempotencyKey, cancellationToken);
        if (existing is null)
            return null;
        if (!IdempotencyRecords.MatchesRequest(existing, requestHash))
            return new(InvitationResendStatus.IdempotencyConflict);
        return new(InvitationResendStatus.Replayed,
            IdempotencyRecords.ReadResponse<InvitationMetadata>(existing, "The stored resend response is invalid."));
    }

    /// <inheritdoc />
    public async Task<InvitationResendResult?> CheckAsync(TenantActor actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT Id FROM dbo.Invitations WITH (UPDLOCK, HOLDLOCK)
            WHERE Id = {input.InvitationId} AND OrganizationId = {input.OrganizationId};
            """, cancellationToken);
        invitation = await db.Set<Invitation>().SingleOrDefaultAsync(
            x => x.Id == input.InvitationId && x.OrganizationId == input.OrganizationId, cancellationToken);
        if (invitation is null)
            return new(InvitationResendStatus.Inaccessible);
        var rolePermissions = await RolePermissions.LockAndReadAsync(db, invitation.RoleCode, cancellationToken);
        if (!PermissionDelegation.CanAssignRole(invitation.RoleCode, actor.Permissions, rolePermissions))
            return new(InvitationResendStatus.Forbidden);
        if (invitation.Version != input.ExpectedVersion)
            return new(InvitationResendStatus.PreconditionFailed);
        if (invitation.Status != "pending" || invitation.ExpiresAt <= now)
            return new(InvitationResendStatus.NotPending);
        var memberExists = await (from membership in db.Set<Membership>().AsNoTracking()
                                  join user in db.Set<User>().AsNoTracking() on membership.UserId equals user.Id
                                  where membership.OrganizationId == input.OrganizationId && membership.IsActive &&
                                        user.NormalizedEmail == invitation.NormalizedEmail
                                  select user.Id).AnyAsync(cancellationToken);
        if (memberExists)
            return new(InvitationResendStatus.AlreadyMember);
        var target = input.InvitationId.ToString();
        if (await db.Set<AuditRecord>().AsNoTracking().AnyAsync(x => x.OrganizationId == input.OrganizationId &&
            x.Action == "invitation.resent" && x.TargetId == target && x.OccurredAt > now.AddMinutes(-1), cancellationToken))
            return new(InvitationResendStatus.RateLimited);
        return null;
    }

    /// <inheritdoc />
    public async Task<InvitationResendResult> CompleteAsync(Guid actorUserId, PreparedInvitation material, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (invitation is null || invitation.Id != input.InvitationId || material.InvitationId != invitation.Id)
            throw new InvalidOperationException("The prepared resend does not match the locked invitation.");

        invitation.TokenHash = material.TokenHash;
        invitation.ExpiresAt = now.AddDays(6);
        invitation.Version = checked(invitation.Version + 1);
        await db.Set<OutboxSecret>().Where(x => x.OrganizationId == input.OrganizationId && x.InvitationId == invitation.Id)
            .ExecuteDeleteAsync(cancellationToken);
        db.Add(new OutboxSecret
        {
            MessageId = material.MessageId, OrganizationId = input.OrganizationId, InvitationId = invitation.Id,
            KeyVersion = material.Secret.KeyVersion, Nonce = material.Secret.Nonce, Ciphertext = material.Secret.Ciphertext,
            Tag = material.Secret.Tag, ExpiresAt = invitation.ExpiresAt
        });
        var metadata = new InvitationMetadata(invitation.Id, invitation.Email, invitation.RoleCode, invitation.ExpiresAt, invitation.Status, invitation.Version);
        var (principalHash, requestHash, operation) = Idempotency();
        db.Add(IdempotencyRecords.Create(principalHash, operation, input.IdempotencyKey, requestHash, metadata, now));
        db.Add(AuditRecords.ForUser(input.OrganizationId, actorUserId, "invitation.resent", "invitation", invitation.Id, now, input.CorrelationId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(InvitationResendStatus.Queued, metadata);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        if (invitation is not null)
            db.Entry(invitation).State = EntityState.Detached;
    }

    private (byte[] PrincipalHash, byte[] RequestHash, string Operation) Idempotency() =>
        (IdempotencyHash.ForPrincipal(input.Issuer, input.Subject),
            IdempotencyRecords.HashJsonRequest(new { input.InvitationId, input.ExpectedVersion }),
            $"invitations.resend.v1:{input.OrganizationId:D}");
}
