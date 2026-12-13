using System.Net.Mail;

namespace Identity.Infrastructure.Email;

/// <summary>Contains the credentials and sender address used for invitation emails.</summary>
public sealed class SendGridSettings
{
    /// <summary>Validates and creates settings for the invitation email provider.</summary>
    /// <param name="apiKey">The SendGrid API key.</param>
    /// <param name="senderEmail">The sender email address.</param>
    public SendGridSettings(string apiKey, string senderEmail)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Any(char.IsWhiteSpace) || apiKey.Any(char.IsControl))
            throw new ArgumentException("The SendGrid API key is invalid.", nameof(apiKey));

        if (!IsValidEmail(senderEmail))
            throw new ArgumentException("The sender email is invalid.", nameof(senderEmail));

        ApiKey = apiKey;
        SenderEmail = senderEmail;
    }

    /// <summary>Gets the SendGrid API key used to authorize email requests.</summary>
    internal string ApiKey { get; }

    /// <summary>Gets the sender email address.</summary>
    public string SenderEmail { get; }

    /// <summary>Checks that an email is a bounded, control-free mailbox address without display-name syntax.</summary>
    /// <param name="email">The email address to validate.</param>
    /// <returns>Whether the address meets the invitation email requirements.</returns>
    internal static bool IsValidEmail(string email) => !string.IsNullOrWhiteSpace(email) && email.Length <= 320 &&
        !email.Any(char.IsControl) && MailAddress.TryCreate(email, out var address) && string.Equals(email, address.Address, StringComparison.Ordinal);
}
