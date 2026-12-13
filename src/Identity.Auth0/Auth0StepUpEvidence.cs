using System.Globalization;
using System.Security.Claims;

namespace Identity.Auth0;

/// <summary>Checks Auth0-issued claims for recent strong authentication evidence.</summary>
public sealed class Auth0StepUpEvidence
{
    private static readonly TimeSpan DefaultMaximumAge = TimeSpan.FromMinutes(5);
    private readonly string issuer;
    private readonly string timestampClaim;
    private readonly string factorClaim;
    private readonly HashSet<string> allowedClients;
    private readonly TimeProvider timeProvider;
    private readonly TimeSpan maximumAge;

    /// <summary>Initializes a verifier for Auth0 strong authentication evidence.</summary>
    /// <param name="issuer">The trusted Auth0 issuer.</param>
    /// <param name="claimNamespace">The namespace containing the MFA evidence claims.</param>
    /// <param name="allowedClients">The client IDs allowed to present evidence.</param>
    /// <param name="timeProvider">The clock used to evaluate evidence age.</param>
    /// <param name="maximumAge">The maximum evidence age, or <see langword="null"/> to use five minutes.</param>
    public Auth0StepUpEvidence(string issuer, string claimNamespace, IEnumerable<string> allowedClients, TimeProvider timeProvider,
        TimeSpan? maximumAge = null)
    {
        if (!Auth0IssuerValidation.IsValid(issuer))
        {
            throw new ArgumentException("The issuer must be an HTTPS origin ending in a slash.", nameof(issuer));
        }

        if (!Uri.TryCreate(claimNamespace, UriKind.Absolute, out var namespaceUri) || namespaceUri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(namespaceUri.UserInfo) || !string.IsNullOrEmpty(namespaceUri.Query) ||
            !string.IsNullOrEmpty(namespaceUri.Fragment) || !claimNamespace.EndsWith('/') || claimNamespace.Length > 400)
        {
            throw new ArgumentException("The claim namespace must be an HTTPS URI ending in a slash.", nameof(claimNamespace));
        }

        ArgumentNullException.ThrowIfNull(allowedClients);

        this.allowedClients = new HashSet<string>(allowedClients, StringComparer.Ordinal);

        if (this.allowedClients.Count == 0 || this.allowedClients.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 256))
        {
            throw new ArgumentException("At least one valid administrative client ID is required.", nameof(allowedClients));
        }

        this.issuer = issuer;
        timestampClaim = claimNamespace + "mfa_at";
        factorClaim = claimNamespace + "mfa_factor";
        this.timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        this.maximumAge = maximumAge ?? DefaultMaximumAge;

        if (this.maximumAge <= TimeSpan.Zero || this.maximumAge > TimeSpan.FromHours(24))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumAge));
        }
    }

    /// <summary>Checks whether a validated bearer has recent, allowed strong-authentication evidence.</summary>
    /// <param name="validatedBearer">A principal whose bearer-token signature, issuer, audience, and lifetime have already been validated.</param>
    /// <returns><see langword="true"/> if the evidence satisfies the configured policy; otherwise, <see langword="false"/>.</returns>
    public bool HasRecentStrongAuthentication(ClaimsPrincipal validatedBearer)
    {
        if (!IsAllowedHuman(validatedBearer))
            return false;

        var timestamp = Single(validatedBearer, timestampClaim);
        var factor = Single(validatedBearer, factorClaim);

        if (factor is not ("otp" or "webauthn-platform" or "webauthn-roaming") ||
            !DateTimeOffset.TryParseExact(timestamp, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var authenticatedAt))
        {
            return false;
        }

        var age = timeProvider.GetUtcNow() - authenticatedAt;
        return age >= TimeSpan.Zero && age <= maximumAge;
    }

    /// <summary>Checks that a validated bearer represents an allowed, non-delegated human identity.</summary>
    /// <param name="validatedBearer">A principal whose bearer token has already been validated.</param>
    /// <returns>Whether the bearer represents an allowed human identity.</returns>
    public bool IsAllowedHuman(ClaimsPrincipal validatedBearer)
    {
        ArgumentNullException.ThrowIfNull(validatedBearer);
        var identities = validatedBearer.Identities.ToArray();
        if (identities.Length != 1 || !identities[0].IsAuthenticated || validatedBearer.HasClaim(x => x.Type == "act"))
            return false;

        var subject = Single(validatedBearer, "sub");
        var client = Single(validatedBearer, "azp");
        return !string.IsNullOrWhiteSpace(subject) && !subject.EndsWith("@clients", StringComparison.Ordinal) &&
            string.Equals(Single(validatedBearer, "iss"), issuer, StringComparison.Ordinal) &&
            client is not null && allowedClients.Contains(client);
    }

    private static string? Single(ClaimsPrincipal principal, string type)
    {
        var values = principal.FindAll(type).Take(2).ToArray();
        return values.Length == 1 ? values[0].Value : null;
    }
}
