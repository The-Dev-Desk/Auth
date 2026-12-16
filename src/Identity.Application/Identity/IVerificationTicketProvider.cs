namespace Identity.Application.Identity;

/// <summary>Creates provider verification links for trusted identities.</summary>
public interface IVerificationTicketProvider
{
    /// <summary>Creates a time-limited verification ticket without sending an email.</summary>
    /// <param name="issuer">The validated issuer.</param>
    /// <param name="subject">The validated subject.</param>
    /// <param name="resultUrl">The server-configured HTTPS return URL.</param>
    /// <param name="lifetimeSeconds">The ticket lifetime in seconds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The provider-hosted verification URL.</returns>
    Task<Uri> CreateVerificationTicketAsync(string issuer, string subject, Uri resultUrl, int lifetimeSeconds,
        CancellationToken cancellationToken);
}
