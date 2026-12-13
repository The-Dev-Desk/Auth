using Identity.Application.Features.Audit;
using Identity.Application.Pagination;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Pagination;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Auditing;

/// <summary>Reads tenant-scoped audit records from the database.</summary>
/// <remarks>Initializes the tenant audit reader.</remarks>
/// <param name="db">The authentication database context.</param>
internal sealed class AuditReader(IdentityDbContext db) : IAuditReader
{
    private readonly IdentityDbContext db = db;

    /// <inheritdoc />
    public async Task<TenantPage<AuditRecordDetails>> AuditAsync(Guid organizationId, Guid? after, int pageSize, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, pageSize);

        var query = db.Set<AuditRecord>().AsNoTracking().Where(x => x.OrganizationId == organizationId);

        if (after.HasValue)
            query = query.Where(x => x.Id.CompareTo(after.Value) > 0);

        var rows = await query.OrderBy(x => x.Id).Take(pageSize + 1)
            .Select(x => new AuditRecordDetails(x.Id, x.ActorType, x.ActorId, x.Action, x.TargetType,
                x.TargetId, x.OccurredAt, x.Reason, x.CorrelationId)).ToListAsync(cancellationToken);
        return TenantReadPage.Create(rows, pageSize, x => x.Id);
    }
}
