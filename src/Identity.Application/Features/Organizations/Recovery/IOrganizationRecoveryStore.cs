using Identity.Application.Features.Organizations.Update;
using Identity.Application.Pagination;

namespace Identity.Application.Features.Organizations.Recovery;

/// <summary>Lists and restores archived organizations owned by an authenticated user.</summary>
public interface IOrganizationRecoveryStore
{
    /// <summary>Lists archived organizations owned by the active user.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider subject.</param>
    /// <param name="after">The continuation identifier.</param>
    /// <param name="pageSize">The maximum number of results.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page, or null if the user is inaccessible.</returns>
    Task<TenantPage<ArchivedOrganization>?> ListAsync(string issuer, string subject, Guid? after, int pageSize, CancellationToken cancellationToken);

    /// <summary>Restores an archived organization owned by the active user.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider subject.</param>
    /// <param name="organizationId">The organization to restore.</param>
    /// <param name="expectedVersion">The expected organization version.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of the restore operation.</returns>
    Task<OrganizationUpdateResult> RestoreAsync(string issuer, string subject, Guid organizationId, long expectedVersion,
        string correlationId, CancellationToken cancellationToken);
}
