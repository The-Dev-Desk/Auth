using Identity.Application.Authorization;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Identity.Infrastructure.Persistence.Invitations.Revoke;

/// <summary>Locks tenant invitation state and commits audited revocation with delivery-secret removal.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="transaction">The database transaction owned by this adapter.</param>
internal sealed class InvitationRevocationTransaction(IdentityDbContext db, IDbContextTransaction transaction) : IInvitationRevocationTransaction
{
    private Invitation? invitation;

    /// <inheritdoc />
    public async Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken)
    {
        var actor = await LockedTenantActor.FindAsync(db, issuer, subject, organizationId, cancellationToken);
        return actor is null ? null : new TenantActor(actor.UserId, actor.Permissions);
    }

    /// <inheritdoc />
    public async Task<InvitationRevocationState?> ReadAsync(Guid organizationId, Guid invitationId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.Invitations WITH (UPDLOCK, HOLDLOCK) WHERE Id = {invitationId} AND OrganizationId = {organizationId};", cancellationToken);
        invitation = await db.Set<Invitation>().SingleOrDefaultAsync(x => x.Id == invitationId && x.OrganizationId == organizationId, cancellationToken);
        return invitation is null ? null : new InvitationRevocationState(invitation.Id, invitation.OrganizationId,
            invitation.Status, invitation.ExpiresAt, invitation.Version);
    }

    /// <inheritdoc />
    public async Task CompleteAsync(InvitationRevocationState state, Guid actorUserId, DateTimeOffset revokedAt,
        string correlationId, CancellationToken cancellationToken)
    {
        if (invitation is null || invitation.Id != state.Id || invitation.OrganizationId != state.OrganizationId || invitation.Version != state.Version)
            throw new InvalidOperationException("The invitation does not match the locked revocation state.");

        invitation.Status = "revoked";
        invitation.Version = checked(invitation.Version + 1);
        await db.Set<OutboxSecret>().Where(x => x.OrganizationId == state.OrganizationId && x.InvitationId == state.Id).ExecuteDeleteAsync(cancellationToken);
        db.Add(AuditRecords.ForUser(state.OrganizationId, actorUserId, "invitation.revoked", "invitation", state.Id, revokedAt, correlationId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}
