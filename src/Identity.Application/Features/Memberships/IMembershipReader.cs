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

    /// <summary>Reads memberships for a bounded set of users in one organization.</summary>
    /// <param name="organizationId">The organization to query.</param>
    /// <param name="userIds">The user identifiers to find.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The matching memberships.</returns>
    Task<IReadOnlyList<MembershipDetails>> MembershipsForUsersAsync(Guid organizationId, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken);
}
