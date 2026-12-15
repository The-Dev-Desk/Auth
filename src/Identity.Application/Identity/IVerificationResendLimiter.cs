namespace Identity.Application.Identity;

/// <summary>Reserves a shared per-identity verification request quota.</summary>
public interface IVerificationResendLimiter
{
    /// <summary>Atomically reserves a request, or returns false if the quota is exhausted.</summary>
    /// <param name="issuer">The validated issuer.</param>
    /// <param name="subject">The validated subject.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether a reservation was made.</returns>
    Task<bool> TryAcquireAsync(string issuer, string subject, CancellationToken cancellationToken);
}
