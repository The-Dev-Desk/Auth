namespace Identity.Application.Features.Organizations;

/// <summary>Reads organization details.</summary>
public interface IOrganizationReader
{
    /// <summary>Finds an organization by identifier.</summary>
    /// <param name="organizationId">The organization to find.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The organization, or <see langword="null"/> if it is not found.</returns>
    Task<OrganizationDetails?> FindAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Counts active memberships in an organization.</summary>
    /// <param name="organizationId">The organization to count.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The number of active memberships.</returns>
    Task<int> CountMembersAsync(Guid organizationId, CancellationToken cancellationToken);
}
