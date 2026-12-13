namespace Identity.Application.Features.Invitations.Secrets;

/// <summary>Protects and recovers invitation delivery secrets.</summary>
public interface IInvitationSecretProtector
{
    /// <summary>Encrypts an invitation secret for the supplied delivery identifiers.</summary>
    /// <param name="organizationId">The owning organization identifier.</param>
    /// <param name="invitationId">The invitation identifier.</param>
    /// <param name="messageId">The delivery message identifier.</param>
    /// <param name="token">The plaintext invitation secret.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The protected invitation secret.</returns>
    Task<ProtectedInvitationSecret> ProtectAsync(Guid organizationId, Guid invitationId, Guid messageId,
        ReadOnlyMemory<byte> token, CancellationToken cancellationToken);
    /// <summary>Decrypts an invitation secret for the supplied delivery identifiers.</summary>
    /// <param name="organizationId">The owning organization identifier.</param>
    /// <param name="invitationId">The invitation identifier.</param>
    /// <param name="messageId">The delivery message identifier.</param>
    /// <param name="secret">The protected invitation secret.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The plaintext secret as owned bytes.</returns>
    Task<byte[]> UnprotectAsync(Guid organizationId, Guid invitationId, Guid messageId,
        ProtectedInvitationSecret secret, CancellationToken cancellationToken);
}
