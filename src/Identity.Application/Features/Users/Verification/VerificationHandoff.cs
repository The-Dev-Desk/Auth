namespace Identity.Application.Features.Users.Verification;

/// <summary>Contains protected information needed to continue email verification.</summary>
/// <param name="Issuer">The provider issuer.</param>
/// <param name="Subject">The provider subject.</param>
/// <param name="Email">The provider email when the link was issued.</param>
/// <param name="Ticket">The provider-hosted verification URL.</param>
/// <param name="Invitation">An optional invitation credential.</param>
/// <param name="ExpiresAt">The handoff expiry.</param>
public sealed record VerificationHandoff(string Issuer, string Subject, string Email, Uri Ticket,
    string? Invitation, DateTimeOffset ExpiresAt);

/// <summary>Protects verification handoffs against disclosure and tampering.</summary>
public interface IVerificationHandoffProtector
{
    /// <summary>Protects a handoff for inclusion in an email link.</summary>
    /// <param name="handoff">The handoff to protect.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The opaque handoff credential.</returns>
    Task<string> ProtectAsync(VerificationHandoff handoff, CancellationToken cancellationToken);

    /// <summary>Authenticates and reads a handoff credential.</summary>
    /// <param name="credential">The opaque handoff credential.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The handoff, or null if the credential is invalid.</returns>
    Task<VerificationHandoff?> UnprotectAsync(string? credential, CancellationToken cancellationToken);
}
