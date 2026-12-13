namespace Identity.Application.Features.Invitations.Delivery;

/// <summary>Claims and updates leased invitation delivery work.</summary>
public interface IInvitationDeliveryStore
{
    /// <summary>Claims due invitation delivery attempts.</summary>
    /// <param name="workerId">The claiming worker identifier.</param>
    /// <param name="maximumCount">The maximum number of items to claim.</param>
    /// <param name="maxAttempts">The maximum allowed delivery attempts.</param>
    /// <param name="leaseDuration">The duration of each lease.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The claimed delivery leases.</returns>
    Task<IReadOnlyList<LeasedInvitationDelivery>> ClaimAsync(string workerId, int maximumCount, int maxAttempts,
        TimeSpan leaseDuration, CancellationToken cancellationToken);
    /// <summary>Reads delivery content while a lease is valid.</summary>
    /// <param name="lease">The delivery lease.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The protected content, or <see langword="null"/> if it is unavailable under the lease.</returns>
    Task<InvitationDeliveryContent?> ReadAsync(LeasedInvitationDelivery lease, CancellationToken cancellationToken);
    /// <summary>Completes delivery and removes its protected material while the lease is valid.</summary>
    /// <param name="lease">The delivery lease.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns><see langword="true"/> if delivery was completed.</returns>
    Task<bool> CompleteAsync(LeasedInvitationDelivery lease, CancellationToken cancellationToken);
    /// <summary>Schedules a retry or marks a leased delivery as failed.</summary>
    /// <param name="lease">The delivery lease.</param>
    /// <param name="maxAttempts">The maximum allowed attempts.</param>
    /// <param name="delay">The delay before another attempt.</param>
    /// <param name="permanent">Whether the failure is permanent.</param>
    /// <param name="failureCode">A non-sensitive failure identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The retry outcome.</returns>
    Task<InvitationDeliveryRetryResult> RetryAsync(LeasedInvitationDelivery lease, int maxAttempts, TimeSpan delay,
        bool permanent, string failureCode, CancellationToken cancellationToken);
    /// <summary>Deletes expired delivery secrets in a bounded batch.</summary>
    /// <param name="maximumCount">The maximum number of secrets to delete.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The number of secrets deleted.</returns>
    Task<int> DeleteExpiredSecretsAsync(int maximumCount, CancellationToken cancellationToken);
}
