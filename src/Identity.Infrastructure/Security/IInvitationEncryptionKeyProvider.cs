namespace Identity.Infrastructure.Security;

/// <summary>Provides owned invitation encryption key material.</summary>
public interface IInvitationEncryptionKeyProvider
{
    /// <summary>Retrieves the active key and its version.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The active key with owned key bytes.</returns>
    Task<InvitationEncryptionKey> GetOwnedActiveKeyAsync(CancellationToken cancellationToken);

    /// <summary>Retrieves the owned bytes for a specific key version.</summary>
    /// <param name="version">The key version to retrieve.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The owned key bytes.</returns>
    Task<byte[]> GetOwnedKeyAsync(string version, CancellationToken cancellationToken);
}
