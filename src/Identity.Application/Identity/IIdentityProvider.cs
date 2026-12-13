namespace Identity.Application.Identity;

/// <summary>Retrieves identity profiles from a trusted provider.</summary>
public interface IIdentityProvider
{
    /// <summary>Retrieves the profile for a provider identity.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The provider identity profile.</returns>
    Task<IdentityProfile> GetProfileAsync(string issuer, string subject, CancellationToken cancellationToken);
}
