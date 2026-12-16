namespace Identity.Application.Features.Users.Verification;

/// <summary>Contains trusted verification handoff destinations.</summary>
public sealed class VerificationHandoffSettings
{
    /// <summary>Creates settings for the configured issuer and SPA origin.</summary>
    /// <param name="issuer">The configured identity issuer.</param>
    /// <param name="spaOrigin">The trusted HTTPS SPA origin.</param>
    public VerificationHandoffSettings(string issuer, Uri spaOrigin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentNullException.ThrowIfNull(spaOrigin);
        if (!spaOrigin.IsAbsoluteUri || spaOrigin.Scheme != Uri.UriSchemeHttps || spaOrigin.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(spaOrigin.UserInfo) || !string.IsNullOrEmpty(spaOrigin.Query) ||
            !string.IsNullOrEmpty(spaOrigin.Fragment))
            throw new ArgumentException("The SPA origin must be an HTTPS origin.", nameof(spaOrigin));
        Issuer = issuer;
        EmailUrl = new Uri(spaOrigin, "/email-verification");
        ReturnUrl = new Uri(spaOrigin, "/email-verification?handoff=complete");
    }

    /// <summary>Gets the expected identity issuer.</summary>
    public string Issuer { get; }
    /// <summary>Gets the email link destination.</summary>
    public Uri EmailUrl { get; }
    /// <summary>Gets the fixed Auth0 return destination.</summary>
    public Uri ReturnUrl { get; }
}
