namespace Identity.Application.Identity;

/// <summary>Contains an identity provider's profile for a subject.</summary>
/// <param name="Issuer">The identity provider issuer.</param>
/// <param name="Subject">The provider-issued subject.</param>
/// <param name="Email">The provider-reported email address.</param>
/// <param name="EmailVerified">Whether the provider has verified the email address.</param>
/// <param name="DisplayName">The provider-reported display name.</param>
public sealed record IdentityProfile(string Issuer, string Subject, string Email, bool EmailVerified, string DisplayName);
