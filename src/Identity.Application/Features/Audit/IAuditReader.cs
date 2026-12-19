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

    /// <summary>Reads audit records from newest to oldest, using the record ID to break timestamp ties.</summary>
    /// <param name="organizationId">The organization to query.</param>
    /// <param name="after">The ID of the last record on the preceding page, if any.</param>
    /// <param name="pageSize">The maximum number of items.</param>
    /// <param name="action">The exact event type to include, or null for all types.</param>
    /// <param name="from">The inclusive starting instant, or null.</param>
    /// <param name="until">The exclusive ending instant, or null.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A page of audit records, or null if the continuation record is not in this organization.</returns>
    Task<TenantPage<AuditRecordDetails>?> RecentAsync(Guid organizationId, Guid? after, int pageSize, string? action,
        DateTimeOffset? from, DateTimeOffset? until, CancellationToken cancellationToken);

    /// <summary>Resolves currently available people for a previously read audit page.</summary>
    /// <param name="organizationId">The organization to query.</param>
    /// <param name="records">The authorized audit records to enrich.</param>
    /// <param name="includeUsers">Whether the viewer may read organization users.</param>
    /// <param name="includeMemberships">Whether the viewer may read memberships.</param>
    /// <param name="includeInvitations">Whether the viewer may read invitations.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The records with currently available authorized email addresses.</returns>
    Task<IReadOnlyList<AuditRecordDetails>> ResolvePeopleAsync(Guid organizationId, IReadOnlyList<AuditRecordDetails> records,
        bool includeUsers, bool includeMemberships, bool includeInvitations, CancellationToken cancellationToken);
}
