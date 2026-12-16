namespace Identity.Contracts.V1.Users;

/// <summary>Contains an optional invitation for a verification email.</summary>
/// <param name="Invitation">The invitation credential, if applicable.</param>
public sealed record VerificationEmailRequest(string? Invitation);

/// <summary>Contains an opaque verification handoff credential.</summary>
/// <param name="Credential">The handoff credential from the email link.</param>
public sealed record ResolveVerificationHandoffRequest(string? Credential);

/// <summary>Contains the next step for a verified handoff.</summary>
/// <param name="Verified">Whether the provider reports verification complete.</param>
/// <param name="Ticket">The provider verification URL, when needed.</param>
/// <param name="Subject">The verified provider subject, when complete.</param>
/// <param name="Email">The verified email, when complete.</param>
/// <param name="Invitation">The invitation credential, when applicable.</param>
public sealed record VerificationHandoffResponse(bool Verified, Uri? Ticket, string? Subject, string? Email, string? Invitation);
