using Identity.Application.Validation;
using Identity.Domain;

namespace Identity.Application.Features.Users.Update;

/// <summary>Validates tenant user updates before passing them to the store.</summary>
/// <param name="store">The store that applies tenant user updates.</param>
public sealed class UpdateTenantUserService(ITenantUserUpdateStore store)
{
    /// <summary>Requests a tenant display name update.</summary>
    /// <param name="issuer">The actor's identity provider issuer.</param>
    /// <param name="subject">The actor's provider-issued subject.</param>
    /// <param name="organizationId">The user's organization.</param>
    /// <param name="userId">The user to update.</param>
    /// <param name="displayName">The requested tenant display name.</param>
    /// <param name="expectedVersion">The expected membership version.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The update result.</returns>
    public Task<TenantUserUpdateResult> UpdateAsync(string issuer, string subject, Guid organizationId, Guid userId,
        string displayName, long expectedVersion, string correlationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("The organization ID must not be empty.", nameof(organizationId));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("The user ID must not be empty.", nameof(userId));
        }

        if (!TenantUserDisplayNameRules.IsValid(displayName))
        {
            throw new ArgumentException("The display name is invalid.", nameof(displayName));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(expectedVersion);

        RequestIdentifierValidation.ValidateCorrelationId(correlationId);

        return UpdateValidatedAsync(issuer, subject, organizationId, userId, displayName.Trim(), expectedVersion, correlationId, cancellationToken);
    }

    private async Task<TenantUserUpdateResult> UpdateValidatedAsync(string issuer, string subject, Guid organizationId, Guid userId,
        string displayName, long expectedVersion, string correlationId, CancellationToken cancellationToken)
    {
        await using var transaction = await store.BeginAsync(cancellationToken);
        var actor = await transaction.FindActorAsync(issuer, subject, organizationId, cancellationToken);

        if (actor is null)
            return new(TenantUserUpdateStatus.Inaccessible);

        if (!actor.Permissions.Contains(PermissionCodes.Tenant.UserWrite, StringComparer.Ordinal))
            return new(TenantUserUpdateStatus.Forbidden);

        var user = await transaction.ReadAsync(organizationId, userId, cancellationToken);

        if (user is null)
            return new(TenantUserUpdateStatus.Inaccessible);

        if (user.Version != expectedVersion)
            return new(TenantUserUpdateStatus.PreconditionFailed);

        var details = new TenantUserDetails(user.Id, displayName, user.Email, user.Status, user.Version);

        if (string.Equals(user.DisplayName, displayName, StringComparison.Ordinal))
            return new(TenantUserUpdateStatus.Unchanged, details);

        var version = checked(user.Version + 1);
        await transaction.CompleteAsync(organizationId, user.Id, actor.UserId, displayName, expectedVersion, correlationId, cancellationToken);
        return new(TenantUserUpdateStatus.Updated, details with { Version = version });
    }
}
