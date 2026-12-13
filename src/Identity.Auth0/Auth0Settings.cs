namespace Identity.Auth0;

/// <summary>Contains the issuer and management API credentials for Auth0.</summary>
public sealed class Auth0Settings
{
    /// <summary>Initializes Auth0 connection settings.</summary>
    /// <param name="issuer">The Auth0 HTTPS issuer origin ending in a slash.</param>
    /// <param name="clientId">The management API client identifier.</param>
    /// <param name="clientSecret">The management API client secret.</param>
    /// <exception cref="ArgumentException">The issuer is invalid, or the client identifier or secret is null or whitespace.</exception>
    public Auth0Settings(string issuer, string clientId, string clientSecret)
    {
        if (!Auth0IssuerValidation.IsValid(issuer))
        {
            throw new ArgumentException("The Auth0 issuer must be an HTTPS origin ending in a slash.", nameof(issuer));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientSecret);

        Issuer = issuer;
        ClientId = clientId;
        ClientSecret = clientSecret;
    }

    /// <summary>Gets the Auth0 issuer origin.</summary>
    public string Issuer { get; }

    /// <summary>Gets the management API client identifier.</summary>
    internal string ClientId { get; }
    /// <summary>Gets the management API client secret.</summary>
    internal string ClientSecret { get; }
}
