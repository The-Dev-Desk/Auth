namespace Identity.Application.Authorization;

/// <summary>Checks an identity's current access to a tenant.</summary>
public interface IUserTenantAuthorization
{
    /// <summary>Checks tenant access, an optional permission, and the MFA requirement.</summary>
    /// <param name="issuer">The identity provider's issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <param name="organizationId">The selected organization.</param>
    /// <param name="permission">The required tenant permission, or <see langword="null"/> to check membership only.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The access decision and whether MFA is required.</returns>
    Task<TenantAccessDecision> CheckAccessAsync(
        string issuer, string subject, Guid organizationId, string? permission, CancellationToken cancellationToken = default);
}
