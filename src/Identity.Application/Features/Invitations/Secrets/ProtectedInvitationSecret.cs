namespace Identity.Application.Features.Invitations.Secrets;

/// <summary>Contains encrypted invitation delivery material.</summary>
/// <param name="KeyVersion">The encryption key version.</param>
/// <param name="Nonce">The encryption nonce.</param>
/// <param name="Ciphertext">The encrypted secret.</param>
/// <param name="Tag">The authentication tag.</param>
public sealed record ProtectedInvitationSecret(string KeyVersion, byte[] Nonce, byte[] Ciphertext, byte[] Tag);
