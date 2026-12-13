using Identity.Application.Pagination;

namespace Identity.Application.Features.Audit;

/// <summary>Reads tenant audit records.</summary>
public interface IAuditReader
{
    /// <summary>Reads a page of organization audit records.</summary>
    /// <param name="organizationId">The organization to query.</param>
    /// <param name="after">The continuation identifier, if any.</param>
    /// <param name="pageSize">The maximum number of items.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A page of audit records.</returns>
    Task<TenantPage<AuditRecordDetails>> AuditAsync(Guid organizationId, Guid? after, int pageSize, CancellationToken cancellationToken);
}
