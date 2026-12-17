using Identity.Application.Authorization;
using Identity.Application.Features.Memberships;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using DomainMembership = Identity.Domain.Memberships.Membership;

namespace Identity.Infrastructure.Persistence.Memberships;

/// <summary>Adapts membership mutation transactions to SQL Server.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="transaction">The database transaction owned by this adapter.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class MembershipMutationTransaction(IdentityDbContext db, IDbContextTransaction transaction, TimeProvider timeProvider)
    : IMembershipMutationTransaction
{
    /// <inheritdoc />
    public async Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken)
    {
        var actor = await LockedTenantActor.FindAsync(db, issuer, subject, organizationId, cancellationToken);
        return actor is null ? null : new TenantActor(actor.UserId, actor.Permissions);
    }

    /// <inheritdoc />
    public async Task<MembershipState?> ReadMembershipAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.Memberships WITH (UPDLOCK, HOLDLOCK) WHERE Id = {membershipId} AND OrganizationId = {organizationId};", cancellationToken);
        var membership = await db.Set<Membership>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == membershipId && x.OrganizationId == organizationId, cancellationToken);
        return membership is null ? null : new MembershipState(MembershipMapping.ToDomain(membership), membership.Version);
    }

    /// <inheritdoc />
    public Task<Guid> ReadOrganizationOwnerAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.Set<Organization>().Where(x => x.Id == organizationId).Select(x => x.OwnerUserId).SingleAsync(cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ReadRolePermissionsAsync(string roleCode, CancellationToken cancellationToken) =>
        RolePermissions.LockAndReadAsync(db, roleCode, cancellationToken);

    /// <inheritdoc />
    public async Task RemoveAsync(DomainMembership membership, Guid actorUserId, long expectedVersion, string correlationId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            EXEC dbo.usp_RemoveMembership @OrganizationId={membership.OrganizationId}, @MembershipId={membership.Id}, @ExpectedVersion={expectedVersion};
            """, cancellationToken);
        await RequireSsoTicketRevocationAsync(membership, cancellationToken);
        db.Add(AuditRecords.ForUser(membership.OrganizationId, actorUserId, "membership.removed", "membership", membership.Id,
            timeProvider.GetUtcNow(), correlationId,
            beforeJson: AuditRecords.Serialize(new { userId = membership.UserId, role = membership.RoleCode })));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task ChangeRoleAsync(DomainMembership membership, Guid actorUserId, string roleCode, long expectedVersion, string correlationId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            EXEC dbo.usp_ChangeMembershipRole @OrganizationId={membership.OrganizationId}, @MembershipId={membership.Id},
                @ExpectedVersion={expectedVersion}, @RoleCode={roleCode};
            """, cancellationToken);
        await RequireSsoTicketRevocationAsync(membership, cancellationToken);
        db.Add(AuditRecords.ForUser(membership.OrganizationId, actorUserId, "membership.role_changed", "membership", membership.Id,
            timeProvider.GetUtcNow(), correlationId,
            beforeJson: AuditRecords.Serialize(new { role = membership.RoleCode }),
            afterJson: AuditRecords.Serialize(new { role = roleCode })));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task RequireSsoTicketRevocationAsync(DomainMembership membership, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await db.Set<OrganizationSsoTicket>()
            .Where(x => x.OrganizationId == membership.OrganizationId && x.ActorUserId == membership.UserId &&
                x.RevocationRequestedAt == null && x.RevocationRequiredAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevocationRequiredAt, now), cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}
