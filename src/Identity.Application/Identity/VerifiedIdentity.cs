using System.Net.Mail;

namespace Identity.Application.Identity;

/// <summary>Validates identity provider profiles used as verified identities.</summary>
internal static class VerifiedIdentity
{
    /// <summary>Validates that a provider profile matches the requested verified identity.</summary>
    /// <param name="profile">The provider identity profile.</param>
    /// <param name="issuer">The expected issuer.</param>
    /// <param name="subject">The expected subject.</param>
    public static void Validate(IdentityProfile profile, string issuer, string subject)
    {
        if (profile is null || !string.Equals(profile.Issuer, issuer, StringComparison.Ordinal) ||
            !string.Equals(profile.Subject, subject, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The identity provider returned a different identity.");
        }

        if (!profile.EmailVerified)
        {
            throw new IdentityNotVerifiedException();
        }

        if (string.IsNullOrWhiteSpace(profile.Email) || profile.Email.Length > 320 ||
            !MailAddress.TryCreate(profile.Email, out var email) || !string.Equals(email.Address, profile.Email, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(profile.DisplayName) || profile.DisplayName.Length > 200 || profile.DisplayName.Any(char.IsControl))
        {
            throw new InvalidOperationException("The identity provider returned an invalid verified profile.");
        }
    }
}
