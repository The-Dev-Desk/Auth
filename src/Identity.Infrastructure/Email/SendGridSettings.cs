using System.Net.Mail;

namespace Identity.Infrastructure.Email;

/// <summary>Contains the credentials, sender, and template used for invitation emails.</summary>
public sealed class SendGridSettings
{
    /// <summary>Validates and creates settings for the invitation email provider.</summary>
    /// <param name="apiKey">The SendGrid API key.</param>
    /// <param name="senderEmail">The sender email address.</param>
    /// <param name="templateId">The SendGrid dynamic template ID.</param>
    /// <exception cref="ArgumentException">A setting is invalid.</exception>
    public SendGridSettings(string apiKey, string senderEmail, string templateId)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Any(char.IsWhiteSpace) || apiKey.Any(char.IsControl))
            throw new ArgumentException("The SendGrid API key is invalid.", nameof(apiKey));

        if (!IsValidEmail(senderEmail))
            throw new ArgumentException("The sender email is invalid.", nameof(senderEmail));

        if (string.IsNullOrEmpty(templateId) || templateId.Length > 128 ||
            !templateId.StartsWith("d-", StringComparison.Ordinal) || templateId.Length == 2 ||
            !templateId.Skip(2).All(char.IsAsciiHexDigit))
            throw new ArgumentException("The SendGrid dynamic template ID is invalid.", nameof(templateId));

        ApiKey = apiKey;
        SenderEmail = senderEmail;
        TemplateId = templateId;
    }

    /// <summary>Gets the SendGrid API key used to authorize email requests.</summary>
    internal string ApiKey { get; }

    /// <summary>Gets the sender email address.</summary>
    public string SenderEmail { get; }

    /// <summary>Gets the SendGrid dynamic template ID.</summary>
    public string TemplateId { get; }

    /// <summary>Checks that an email is a bounded, control-free mailbox address without display-name syntax.</summary>
    /// <param name="email">The email address to validate.</param>
    /// <returns>Whether the address meets the invitation email requirements.</returns>
    internal static bool IsValidEmail(string email) => !string.IsNullOrWhiteSpace(email) && email.Length <= 320 &&
        !email.Any(char.IsControl) && MailAddress.TryCreate(email, out var address) && string.Equals(email, address.Address, StringComparison.Ordinal);
}
