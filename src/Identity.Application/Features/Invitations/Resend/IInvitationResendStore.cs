using Identity.Application.Features.Invitations.Create;

namespace Identity.Application.Features.Invitations.Resend;

/// <summary>Starts resend transactions and prepares protected delivery material.</summary>
public interface IInvitationResendStore
{
    /// <summary>Starts a transaction for the request.</summary>
    /// <param name="input">The authenticated resend request.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The new transaction.</returns>
    Task<IInvitationResendTransaction> BeginAsync(InvitationResendInput input, CancellationToken cancellationToken);

    /// <summary>Prepares a replacement token encrypted for the existing invitation.</summary>
    /// <param name="organizationId">The organization owning the invitation.</param>
    /// <param name="invitationId">The invitation to resend.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The protected replacement material.</returns>
    Task<PreparedInvitation> PrepareAsync(Guid organizationId, Guid invitationId, CancellationToken cancellationToken);
}
