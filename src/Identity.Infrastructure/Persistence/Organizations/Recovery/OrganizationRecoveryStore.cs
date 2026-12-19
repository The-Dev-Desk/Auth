using Identity.Application.Features.Organizations.Recovery;
using Identity.Application.Features.Organizations.Update;
using Identity.Application.Pagination;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Organizations.Recovery;

/// <summary>Implements owner-scoped organization recovery using transactional SQL operations.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The audit clock.</param>
internal sealed class OrganizationRecoveryStore(IdentityDbContext db, TimeProvider timeProvider) : IOrganizationRecoveryStore
{
    /// <inheritdoc />
    public async Task<TenantPage<ArchivedOrganization>?> ListAsync(string issuer, string subject, Guid? after, int pageSize, CancellationToken cancellationToken)
    {
        if (pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize));

        var userId = await (from identity in db.Set<ExternalIdentity>().AsNoTracking()
                            join user in db.Set<User>().AsNoTracking() on identity.UserId equals user.Id
                            where identity.Issuer == issuer && identity.Subject == subject && user.Status == "active"
                            select (Guid?)user.Id).SingleOrDefaultAsync(cancellationToken);
        if (userId is null)
            return null;

        var query = db.Set<Organization>().AsNoTracking()
            .Where(x => x.OwnerUserId == userId && x.Status == "archived");
        if (after.HasValue)
            query = query.Where(x => x.Id.CompareTo(after.Value) > 0);

        var rows = await query.OrderBy(x => x.Id).Take(pageSize + 1)
            .Select(x => new ArchivedOrganization(x.Id, x.Name, x.Version)).ToListAsync(cancellationToken);
        Guid? next = rows.Count > pageSize ? rows[pageSize - 1].Id : null;
        return new TenantPage<ArchivedOrganization>([.. rows.Take(pageSize)], next);
    }

    /// <inheritdoc />
    public async Task<OrganizationUpdateResult> RestoreAsync(string issuer, string subject, Guid organizationId, long expectedVersion,
        string correlationId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CoreLock.AcquireAsync(db, cancellationToken);
        var actorId = await db.Set<ExternalIdentity>().AsNoTracking()
            .Where(x => x.Issuer == issuer && x.Subject == subject).Select(x => (Guid?)x.UserId).SingleOrDefaultAsync(cancellationToken);
        if (actorId is null)
            return new(OrganizationUpdateStatus.Inaccessible);

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT Id FROM dbo.ExternalIdentities WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {actorId.Value};
            SELECT Id FROM dbo.Organizations WITH (UPDLOCK, HOLDLOCK) WHERE Id = {organizationId};
            SELECT Id FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = {actorId.Value};
            SELECT Id FROM dbo.Memberships WITH (UPDLOCK, HOLDLOCK) WHERE OrganizationId = {organizationId} AND UserId = {actorId.Value};
            """, cancellationToken);
        var state = await (from identity in db.Set<ExternalIdentity>().AsNoTracking()
                           join user in db.Set<User>().AsNoTracking() on identity.UserId equals user.Id
                           join membership in db.Set<Membership>().AsNoTracking() on user.Id equals membership.UserId
                           join organization in db.Set<Organization>().AsNoTracking() on membership.OrganizationId equals organization.Id
                           where identity.Issuer == issuer && identity.Subject == subject && user.Id == actorId &&
                               user.Status == "active" && organization.Id == organizationId && organization.Status == "archived" &&
                               organization.OwnerUserId == user.Id && membership.IsActive && membership.RoleCode == RoleCodes.Owner
                           select new { organization.Name, organization.Version, membership.RoleCode }).SingleOrDefaultAsync(cancellationToken);
        if (state is null)
            return new(OrganizationUpdateStatus.Inaccessible);

        var permissions = await RolePermissions.LockAndReadAsync(db, state.RoleCode, cancellationToken);
        if (!permissions.Contains(PermissionCodes.Tenant.OrganizationWrite))
            return new(OrganizationUpdateStatus.Forbidden);
        if (state.Version != expectedVersion)
            return new(OrganizationUpdateStatus.PreconditionFailed);

        var version = checked(state.Version + 1);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                EXEC dbo.usp_RestoreOrganization @OrganizationId={organizationId}, @OwnerUserId={actorId.Value}, @ExpectedVersion={expectedVersion};
                """, cancellationToken);
        }
        catch (SqlException exception) when (exception.Number == 51306)
        {
            return new(OrganizationUpdateStatus.PurgeInProgress);
        }
        db.Add(AuditRecords.ForUser(organizationId, actorId.Value, "organization.restored", "organization", organizationId,
            timeProvider.GetUtcNow(), correlationId,
            beforeJson: AuditRecords.Serialize(new { state.Name, Status = "archived" }),
            afterJson: AuditRecords.Serialize(new { state.Name, Status = "active" })));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(OrganizationUpdateStatus.Updated, version);
    }
}
