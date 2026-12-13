namespace Identity.Application.Features.Invitations.Create;

/// <summary>Provides invitation creation transactions and encrypted delivery material.</summary>
public interface IInvitationCreationStore
{
    /// <summary>Begins a transaction bound to the creation request.</summary>
    /// <param name="input">The validated invitation creation request.</param>
    /// <param name="normalizedEmail">The normalized invited email address.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The transaction used for authorization, reads, and persistence.</returns>
    Task<IInvitationCreationTransaction> BeginAsync(CreateInvitationInput input, string normalizedEmail, CancellationToken cancellationToken);

    /// <summary>Creates a token hash and encrypted delivery material outside a database transaction.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The prepared invitation material.</returns>
    Task<PreparedInvitation> PrepareAsync(Guid organizationId, CancellationToken cancellationToken);
}
