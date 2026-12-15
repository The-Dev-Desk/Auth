using Identity.Application.Pagination;

namespace Identity.Application.Features.Users;

/// <summary>Reads users in an organization.</summary>
public interface ITenantUserReader
{
    /// <summary>Reads a page of users in an organization.</summary>
    /// <param name="organizationId">The organization to query.</param>
    /// <param name="after">The continuation identifier, if any.</param>
    /// <param name="pageSize">The maximum number of items.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A page of tenant users.</returns>
    Task<TenantPage<TenantUserDetails>> UsersAsync(Guid organizationId, Guid? after, int pageSize, CancellationToken cancellationToken);

    /// <summary>Reads tenant users ordered by email and identifier.</summary>
    /// <param name="organizationId">The organization to query.</param>
    /// <param name="search">An optional email search.</param>
    /// <param name="after">The continuation position, if any.</param>
    /// <param name="pageSize">The maximum number of items.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>An alphabetically ordered page of tenant users.</returns>
    Task<AlphabeticalPage<TenantUserDetails>> SearchUsersAsync(Guid organizationId, string search,
        AlphabeticalCursor? after, int pageSize, CancellationToken cancellationToken);

    /// <summary>Reads one user in an organization.</summary>
    /// <param name="organizationId">The organization to query.</param>
    /// <param name="userId">The user to find.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The tenant user, or <see langword="null"/> if not found.</returns>
    Task<TenantUserDetails?> UserAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);
}
