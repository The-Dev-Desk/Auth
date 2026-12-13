using Auth.Application.Authorization;
using Auth.Application.Features.Users.Update;
using Auth.Infrastructure.Persistence.Auditing;
using Auth.Infrastructure.Persistence.Authorization;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Auth.Infrastructure.Persistence.Users.Update;

/// <summary>Locks tenant user state and commits audited display-name updates through SQL Server.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="transaction">The database transaction owned by this adapter.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class TenantUserUpdateTransaction(AuthDbContext db, IDbContextTransaction transaction, TimeProvider timeProvider)
    : ITenantUserUpdateTransaction
{
    /// <inheritdoc />
    public async Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken)
    {
        var actor = await LockedTenantActor.FindAsync(db, issuer, subject, organizationId, cancellationToken);
        return actor is null ? null : new TenantActor(actor.UserId, actor.Permissions);
    }

    /// <inheritdoc />
    public async Task<TenantUserUpdateState?> ReadAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT Id FROM dbo.Memberships WITH (UPDLOCK, HOLDLOCK) WHERE OrganizationId = {organizationId} AND UserId = {userId};
            """, cancellationToken);
        return await (from membership in db.Set<Membership>().AsNoTracking()
                      join user in db.Set<User>().AsNoTracking() on membership.UserId equals user.Id
                      where membership.OrganizationId == organizationId && membership.UserId == userId && membership.IsActive
                      select new TenantUserUpdateState(user.Id, membership.TenantDisplayName, user.Email, user.Status, membership.Version))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task CompleteAsync(Guid organizationId, Guid userId, Guid actorUserId, string displayName, long expectedVersion,
        string correlationId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            EXEC dbo.usp_UpdateTenantDisplayName @OrganizationId={organizationId}, @UserId={userId},
                @ExpectedVersion={expectedVersion}, @DisplayName={displayName};
            """, cancellationToken);
        db.Add(AuditRecords.ForUser(organizationId, actorUserId, "user.updated", "user", userId, timeProvider.GetUtcNow(), correlationId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}
