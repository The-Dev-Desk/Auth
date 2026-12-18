using System.Text;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Application.Validation;

namespace Identity.Application.Features.Users.Current;

/// <summary>Registers a verified identity without creating an organization.</summary>
/// <param name="identityProvider">The trusted provider profile source.</param>
/// <param name="store">The account registration store.</param>
/// <param name="connectionPolicy">The optional restriction on uninvited registrations.</param>
public sealed class AccountRegistrationService(IIdentityProvider identityProvider, IAccountRegistrationStore store,
    OnboardingConnectionPolicy? connectionPolicy = null)
{
    /// <summary>Creates or retrieves the authenticated user's active account.</summary>
    /// <param name="issuer">The authenticated identity issuer.</param>
    /// <param name="subject">The authenticated provider subject.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The active application account.</returns>
    public async Task<CurrentUserDetails> RegisterAsync(string issuer, string subject, string correlationId,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var issuerUri) || issuerUri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(issuerUri.UserInfo) || Encoding.UTF8.GetByteCount(issuer) > 512)
            throw new ArgumentException("The issuer must be an HTTPS issuer of at most 512 bytes.", nameof(issuer));

        if (string.IsNullOrWhiteSpace(subject) || Encoding.UTF8.GetByteCount(subject) > 512)
            throw new ArgumentException("The subject must contain 1 to 512 UTF-8 bytes.", nameof(subject));

        RequestIdentifierValidation.ValidateCorrelationId(correlationId);
        var profile = await identityProvider.GetProfileAsync(issuer, subject, cancellationToken);
        VerifiedIdentity.Validate(profile, issuer, subject);

        if (connectionPolicy is not null && !connectionPolicy.IsAllowed(profile))
            throw new InvitationRequiredException();

        return await store.RegisterAsync(profile, correlationId, cancellationToken);
    }
}
