namespace Identity.Application.Identity;

/// <summary>Checks whether a known provider identity is blocked from application access.</summary>
public interface IIdentityAccessStore
{
    /// <summary>Determines whether an identity belongs to a non-active local account.</summary>
    /// <param name="issuer">The validated issuer.</param>
    /// <param name="subject">The validated subject.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when the linked account is blocked; false for active or not-yet-registered identities.</returns>
    Task<bool> IsBlockedAsync(string issuer, string subject, CancellationToken cancellationToken);
}
