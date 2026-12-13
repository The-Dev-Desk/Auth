using Identity.Application.Operations;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Operations;

/// <summary>Deletes expired idempotency responses and expires locked invitation batches with audit records.</summary>
/// <param name="db">The authentication database context.</param>
internal sealed class OperationalCleanupStore(IdentityDbContext db) : IOperationalCleanupStore
{
    /// <inheritdoc />
    public Task<int> DeleteExpiredIdempotencyAsync(int maximumCount, CancellationToken cancellationToken)
    {
        if (maximumCount is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(maximumCount));

        return db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH expired AS (
                SELECT TOP ({maximumCount}) Id FROM dbo.IdempotencyRecords WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK, INDEX([PK_IdempotencyRecords]))
                WHERE ExpiresAt <= SYSUTCDATETIME() ORDER BY ExpiresAt, Id
            )
            DELETE target FROM dbo.IdempotencyRecords AS target JOIN expired ON expired.Id = target.Id;
            """, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int> ExpireInvitationsAsync(int maximumCount, CancellationToken cancellationToken)
    {
        if (maximumCount is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(maximumCount));

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CoreLock.AcquireAsync(db, cancellationToken);
        var now = (await db.Database.SqlQueryRaw<DateTimeOffset>("SELECT TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00') AS [Value]").ToListAsync(cancellationToken)).Single();
        var tenants = await db.Database.SqlQuery<Guid>($"""
            SELECT TOP (1) organization.Id AS [Value] FROM dbo.Organizations AS organization WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
            WHERE EXISTS (SELECT 1 FROM dbo.Invitations AS invitation WHERE invitation.OrganizationId = organization.Id
                AND invitation.Status = N'pending' AND invitation.ExpiresAt <= {now}) ORDER BY organization.Id
            """).ToListAsync(cancellationToken);

        if (tenants.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return 0;
        }

        var organizationId = tenants[0];
        var ids = await db.Database.SqlQuery<Guid>($"""
            SELECT TOP ({maximumCount}) Id AS [Value] FROM dbo.Invitations WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
            WHERE OrganizationId = {organizationId} AND Status = N'pending' AND ExpiresAt <= {now} ORDER BY ExpiresAt, Id
            """).ToArrayAsync(cancellationToken);

        if (ids.Length != 0)
        {
            await db.Set<OutboxSecret>().Where(x => x.OrganizationId == organizationId && ids.Contains(x.InvitationId)).ExecuteDeleteAsync(cancellationToken);
            var updated = await db.Set<Invitation>().Where(x => ids.Contains(x.Id) && x.Status == "pending")
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "expired").SetProperty(x => x.Version, x => x.Version + 1), cancellationToken);
            if (updated != ids.Length)
                throw new InvalidOperationException("The locked invitation batch could not be expired.");

            foreach (var id in ids)
                db.Add(AuditRecords.ForSystem(organizationId, "maintenance", "invitation.expired", "invitation", id, now, "maintenance"));

            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return ids.Length;
    }
}
