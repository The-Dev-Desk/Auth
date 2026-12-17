namespace Identity.Application.Features.Users.Deletion;

/// <summary>Queues a local-development account deletion after guard and worker checks.</summary>
public interface IDevelopmentAccountDeletionQueue
{
    /// <summary>Persists a deletion request for the authenticated identity and expected user.</summary>
    /// <param name="userId">The user identifier.</param>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The account deletion preparation status.</returns>
    Task<AccountDeletionPreparationStatus> EnqueueAsync(Guid userId, string issuer, string subject,
        string correlationId, CancellationToken cancellationToken);
}
