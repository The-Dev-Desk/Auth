using System.Text;
using Identity.Application.Identity;
using Identity.Application.Validation;
using Identity.Domain.Organizations;

namespace Identity.Application.Features.Onboarding;

/// <summary>Validates identity and creates a user's initial organization.</summary>
/// <param name="identityProvider">The source of the trusted identity profile.</param>
/// <param name="store">The store that persists onboarding.</param>
/// <param name="connectionPolicy">The connection policy, when enterprise SSO is enabled.</param>
public sealed class OnboardingService(IIdentityProvider identityProvider, IOnboardingStore store,
    OnboardingConnectionPolicy? connectionPolicy = null)
{
    /// <summary>Onboards an identity and its initial organization.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <param name="organizationName">The requested organization name.</param>
    /// <param name="idempotencyKey">The key identifying this request.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <param name="description">The optional organization description.</param>
    /// <returns>The created or replayed onboarding result.</returns>
    public async Task<OnboardingResult> CreateOrganizationAsync(
        string issuer, string subject, string organizationName, string idempotencyKey, string correlationId,
        CancellationToken cancellationToken = default, string? description = null)
    {
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var issuerUri) || issuerUri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(issuerUri.UserInfo) || Encoding.UTF8.GetByteCount(issuer) > 512)
        {
            throw new ArgumentException("The issuer must be an HTTPS issuer of at most 512 bytes.", nameof(issuer));
        }

        if (string.IsNullOrWhiteSpace(subject) || Encoding.UTF8.GetByteCount(subject) > 512)
        {
            throw new ArgumentException("The subject must contain 1 to 512 UTF-8 bytes.", nameof(subject));
        }

        if (!OrganizationNameRules.IsValid(organizationName))
        {
            throw new ArgumentException("The organization name must contain 1 to 200 non-control characters.", nameof(organizationName));
        }
        if (!OrganizationDescriptionRules.IsValid(description))
            throw new ArgumentException("The organization description is invalid.", nameof(description));

        if (!RequestIdentifierValidation.IsValidIdempotencyKey(idempotencyKey))
        {
            throw new ArgumentException("The idempotency key must contain 1 to 128 ASCII letters, digits, hyphens, underscores or periods.", nameof(idempotencyKey));
        }

        RequestIdentifierValidation.ValidateCorrelationId(correlationId);

        var profile = await identityProvider.GetProfileAsync(issuer, subject, cancellationToken);
        VerifiedIdentity.Validate(profile, issuer, subject);

        if (connectionPolicy is not null && !connectionPolicy.IsAllowed(profile))
            throw new InvitationRequiredException();

        return await store.CreateAsync(profile, organizationName.Trim(), idempotencyKey, correlationId, cancellationToken,
            string.IsNullOrWhiteSpace(description) ? null : description.Trim());
    }
}
