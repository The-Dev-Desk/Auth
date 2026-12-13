using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Authorization;

/// <summary>Represents an active tenant actor whose identity and permission data are transactionally locked.</summary>
/// <param name="UserId">The application user identifier.</param>
/// <param name="Permissions">The actor's persisted role permissions.</param>
internal sealed record LockedTenantActor(Guid UserId, IReadOnlyList<string> Permissions)
{
    /// <summary>Locks core mutation data and resolves an active user, organization, membership, and role grants.</summary>
    /// <param name="db">The database context with an active transaction.</param>
    /// <param name="issuer">The authenticated provider issuer.</param>
    /// <param name="subject">The authenticated provider subject.</param>
    /// <param name="organizationId">The tenant to authorize.</param>
    /// <param name="cancellationToken">The token used to cancel database operations.</param>
    /// <returns>The locked actor, or null if the identity lacks active tenant access.</returns>
    public static async Task<LockedTenantActor?> FindAsync(IdentityDbContext db, string issuer, string subject,
        Guid organizationId, CancellationToken cancellationToken)
    {
        await CoreLock.AcquireAsync(db, cancellationToken);
        var actorId = await db.Set<ExternalIdentity>().AsNoTracking()
            .Where(x => x.Issuer == issuer && x.Subject == subject).Select(x => (Guid?)x.UserId).SingleOrDefaultAsync(cancellationToken);

        if (actorId is null)
            return null;

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT Id FROM dbo.ExternalIdentities WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {actorId.Value};
            SELECT Id FROM dbo.Organizations WITH (UPDLOCK, HOLDLOCK) WHERE Id = {organizationId};
            SELECT Id FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = {actorId.Value};
            SELECT Id FROM dbo.Memberships WITH (UPDLOCK, HOLDLOCK) WHERE OrganizationId = {organizationId} AND UserId = {actorId.Value};
            """, cancellationToken);
        var actor = await (from identity in db.Set<ExternalIdentity>().AsNoTracking()
                           join user in db.Set<User>().AsNoTracking() on identity.UserId equals user.Id
                           join membership in db.Set<Membership>().AsNoTracking() on user.Id equals membership.UserId
                           join organization in db.Set<Organization>().AsNoTracking() on membership.OrganizationId equals organization.Id
                           where identity.Issuer == issuer && identity.Subject == subject && user.Id == actorId.Value &&
                               user.Status == "active" && organization.Id == organizationId && organization.Status == "active" && membership.IsActive
                           select new { user.Id, membership.RoleCode }).SingleOrDefaultAsync(cancellationToken);

        if (actor is null)
            return null;

        var permissions = await RolePermissions.LockAndReadAsync(db, actor.RoleCode, cancellationToken);
        return new LockedTenantActor(actor.Id, permissions);
    }
}
