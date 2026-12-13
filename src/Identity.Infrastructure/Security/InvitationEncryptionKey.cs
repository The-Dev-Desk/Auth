namespace Identity.Infrastructure.Security;

/// <summary>Contains a versioned invitation encryption key.</summary>
/// <param name="Version">The key version.</param>
/// <param name="Value">The owned key bytes.</param>
public sealed record InvitationEncryptionKey(string Version, byte[] Value);
