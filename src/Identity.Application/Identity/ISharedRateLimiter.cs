namespace Identity.Application.Identity;

/// <summary>Reserves a request budget shared by API replicas.</summary>
public interface ISharedRateLimiter
{
    /// <summary>Atomically checks and reserves the applicable fixed-window budgets.</summary>
    /// <param name="policy">The rate-limit policy identifier.</param>
    /// <param name="keyFingerprint">A keyed fingerprint used to detect inconsistent replica configuration.</param>
    /// <param name="sourceHash">The keyed hash of the request source.</param>
    /// <param name="subjectHash">The keyed hash of the authenticated subject, if any.</param>
    /// <param name="anonymousLimit">The anonymous per-source request limit.</param>
    /// <param name="authenticatedLimit">The authenticated per-source and per-subject request limit.</param>
    /// <param name="globalLimit">The policy-wide request limit.</param>
    /// <param name="cancellationToken">The request cancellation token.</param>
    /// <returns>The reservation result.</returns>
    Task<SharedRateLimitResult> TryAcquireAsync(byte policy, byte[] keyFingerprint, byte[] sourceHash,
        byte[]? subjectHash, int anonymousLimit, int authenticatedLimit, int globalLimit, CancellationToken cancellationToken);
}

/// <summary>Describes a shared rate-limit reservation.</summary>
/// <param name="Allowed">Whether the request was admitted.</param>
/// <param name="RetryAfterSeconds">The seconds until the fixed window ends when rejected.</param>
public readonly record struct SharedRateLimitResult(bool Allowed, int RetryAfterSeconds);
