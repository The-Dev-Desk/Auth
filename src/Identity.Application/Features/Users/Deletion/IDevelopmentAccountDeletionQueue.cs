namespace Identity.Application.Features.Users.Deletion;

/// <summary>Queues a local-development account deletion after guard and worker checks.</summary>
public interface IDevelopmentAccountDeletionQueue
{
    /// <summary>Persists a deletion request for the authenticated identity and expected user.</summary>
    Task<AccountDeletionPreparationStatus> EnqueueAsync(Guid userId, string issuer, string subject,
        string correlationId, CancellationToken cancellationToken);
}
