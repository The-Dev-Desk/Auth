namespace Identity.Auth0;

/// <summary>Contains the issuer, management API audience, and credentials for Auth0.</summary>
public sealed class Auth0Settings
{
    /// <summary>Initializes Auth0 connection settings.</summary>
    /// <param name="issuer">The Auth0 HTTPS issuer origin ending in a slash.</param>
    /// <param name="clientId">The management API client identifier.</param>
    /// <param name="clientSecret">The management API client secret.</param>
    /// <param name="managementIssuer">The canonical Auth0 tenant origin, or null to use the issuer.</param>
    /// <param name="verificationEmailClientId">The application used for verification emails, or null for Auth0's default.</param>
    /// <param name="invitationConnection">The database connection used for invited accounts, or null to disable lookup.</param>
    /// <exception cref="ArgumentException">An issuer is invalid, or the client identifier or secret is null or whitespace.</exception>
    public Auth0Settings(string issuer, string clientId, string clientSecret, string? managementIssuer = null,
        string? verificationEmailClientId = null, string? invitationConnection = null)
    {
        if (!Auth0IssuerValidation.IsValid(issuer))
        {
            throw new ArgumentException("The Auth0 issuer must be an HTTPS origin ending in a slash.", nameof(issuer));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientSecret);

        if (managementIssuer is not null && !Auth0IssuerValidation.IsValid(managementIssuer))
        {
            throw new ArgumentException("The Auth0 management issuer must be an HTTPS origin ending in a slash.", nameof(managementIssuer));
        }

        if (verificationEmailClientId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(verificationEmailClientId);
        if (invitationConnection is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(invitationConnection);

        Issuer = issuer;
        ManagementAudience = (managementIssuer ?? issuer) + "api/v2/";
        ClientId = clientId;
        ClientSecret = clientSecret;
        VerificationEmailClientId = verificationEmailClientId;
        InvitationConnection = invitationConnection;
    }

    /// <summary>Gets the Auth0 issuer origin.</summary>
    public string Issuer { get; }

    /// <summary>Gets the Management API audience based on the canonical tenant origin.</summary>
    internal string ManagementAudience { get; }

    /// <summary>Gets the management API client identifier.</summary>
    internal string ClientId { get; }
    /// <summary>Gets the management API client secret.</summary>
    internal string ClientSecret { get; }
    /// <summary>Gets the application identifier for verification emails.</summary>
    internal string? VerificationEmailClientId { get; }
    /// <summary>Gets the database connection used for invitation account discovery.</summary>
    internal string? InvitationConnection { get; }
}
