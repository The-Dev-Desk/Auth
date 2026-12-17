using Identity.Application.Authorization;
using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Memberships;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using DomainOrganization = Identity.Domain.Organizations.Organization;

namespace Identity.Infrastructure.Persistence.Organizations.TransferOwnership;

/// <summary>Adapts the ownership-transfer transaction to SQL Server.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="transaction">The database transaction owned by this adapter.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class OwnershipTransferTransaction(IdentityDbContext db, IDbContextTransaction transaction, TimeProvider timeProvider)
    : IOwnershipTransferTransaction
{
    /// <inheritdoc />
    public async Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken)
    {
        var actor = await LockedTenantActor.FindAsync(db, issuer, subject, organizationId, cancellationToken);
        return actor is null ? null : new TenantActor(actor.UserId, actor.Permissions);
    }

    /// <inheritdoc />
    public async Task<OwnershipTransferState> ReadStateAsync(Guid organizationId, Guid actorUserId, CancellationToken cancellationToken)
    {
        var organization = await db.Set<Organization>().AsNoTracking().SingleAsync(x => x.Id == organizationId, cancellationToken);
        var owner = await db.Set<Membership>().AsNoTracking()
            .SingleAsync(x => x.OrganizationId == organizationId && x.UserId == actorUserId, cancellationToken);
        return new OwnershipTransferState(new DomainOrganization(organization.Id, organization.OwnerUserId, organization.Status == "active"),
            MembershipMapping.ToDomain(owner), organization.Version, owner.Version);
    }

    /// <inheritdoc />
    public async Task<OwnershipTransferTarget?> ReadTargetAsync(Guid organizationId, Guid targetUserId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT Id FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = {targetUserId};
            SELECT Id FROM dbo.Memberships WITH (UPDLOCK, HOLDLOCK) WHERE OrganizationId = {organizationId} AND UserId = {targetUserId};
            """, cancellationToken);
        var target = await db.Set<User>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == targetUserId, cancellationToken);
        var membership = await db.Set<Membership>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.UserId == targetUserId, cancellationToken);

        if (target?.Status != "active" || membership is null)
            return null;

        return new OwnershipTransferTarget(MembershipMapping.ToDomain(membership), membership.Version);
    }

    /// <inheritdoc />
    public async Task<long> CompleteAsync(Guid organizationId, Guid actorUserId, Guid targetUserId, long expectedVersion,
        string reason, string correlationId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            EXEC dbo.usp_TransferOwnership @OrganizationId={organizationId}, @CurrentOwnerUserId={actorUserId},
                @TargetUserId={targetUserId}, @ExpectedVersion={expectedVersion};
            """, cancellationToken);
        var now = timeProvider.GetUtcNow();
        await db.Set<OrganizationSsoTicket>()
            .Where(x => x.OrganizationId == organizationId && (x.ActorUserId == actorUserId || x.ActorUserId == targetUserId) &&
                x.RevocationRequestedAt == null && x.RevocationRequiredAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevocationRequiredAt, now), cancellationToken);
        var version = await db.Set<Organization>().AsNoTracking()
            .Where(x => x.Id == organizationId).Select(x => x.Version).SingleAsync(cancellationToken);
        db.Add(AuditRecords.ForUser(organizationId, actorUserId, "organization.ownership_transferred", "organization", organizationId,
            timeProvider.GetUtcNow(), correlationId, reason: reason,
            beforeJson: AuditRecords.Serialize(new { ownerUserId = actorUserId }),
            afterJson: AuditRecords.Serialize(new { ownerUserId = targetUserId })));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return version;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}
