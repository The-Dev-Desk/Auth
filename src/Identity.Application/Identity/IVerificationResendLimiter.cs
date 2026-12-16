namespace Identity.Application.Identity;

/// <summary>Reserves a shared per-identity verification request quota.</summary>
public interface IVerificationResendLimiter
{
    /// <summary>Atomically reserves a request, or reports when the quota window ends.</summary>
    /// <param name="issuer">The validated issuer.</param>
    /// <param name="subject">The validated subject.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The reservation result and, if limited, the seconds until the next window.</returns>
    Task<VerificationResendReservation> TryAcquireAsync(string issuer, string subject, CancellationToken cancellationToken);
}

/// <summary>Contains the result of a verification request quota reservation.</summary>
/// <param name="Allowed">Whether a reservation was made.</param>
/// <param name="RetryAfterSeconds">Seconds until the next quota window when limited.</param>
public readonly record struct VerificationResendReservation(bool Allowed, int RetryAfterSeconds);
