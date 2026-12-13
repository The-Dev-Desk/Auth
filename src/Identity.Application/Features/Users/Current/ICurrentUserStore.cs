using Identity.Application.Pagination;

namespace Identity.Application.Features.Users.Current;

/// <summary>Reads the current user and their accessible organizations.</summary>
public interface ICurrentUserStore
{
    /// <summary>Finds the current user by provider identity.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The user, or <see langword="null"/> if inaccessible.</returns>
    Task<CurrentUserDetails?> FindAsync(string issuer, string subject, CancellationToken cancellationToken);
    /// <summary>Finds a page of organizations accessible to the current user.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <param name="after">The continuation identifier, if any.</param>
    /// <param name="pageSize">The maximum number of organizations.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The organization page, or <see langword="null"/> if the user is inaccessible.</returns>
    Task<TenantPage<CurrentUserOrganizationDetails>?> FindOrganizationsAsync(string issuer, string subject, Guid? after,
        int pageSize, CancellationToken cancellationToken);
}
