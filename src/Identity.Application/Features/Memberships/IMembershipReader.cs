using Identity.Application.Pagination;

namespace Identity.Application.Features.Memberships;

/// <summary>Reads organization memberships.</summary>
public interface IMembershipReader
{
    /// <summary>Reads a page of organization memberships.</summary>
    /// <param name="organizationId">The organization to query.</param>
    /// <param name="after">The continuation identifier, if any.</param>
    /// <param name="pageSize">The maximum number of items.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A page of memberships.</returns>
    Task<TenantPage<MembershipDetails>> MembershipsAsync(Guid organizationId, Guid? after, int pageSize, CancellationToken cancellationToken);
}
