namespace Identity.Application.Features.Users.Deletion;

/// <summary>Trusted host evidence for explicitly local account deletion and recovery.</summary>
/// <remarks>
/// A host must keep these values false unless local enrollment, exclusive restore coordination,
/// startup verification and the corresponding retry worker are active. Recovery may run before
/// exposure only while the host holds the same restore exclusion. Revocation must cancel the token.
/// No default implementation is registered.
/// </remarks>
public interface IDevelopmentAccountDeletionGate
{
    /// <summary>Whether the database has passed the shared guard and remains protected against restore.</summary>
    bool IsGuardActive { get; }
    /// <summary>Whether an active retry worker can recover durable requests after restart.</summary>
    bool IsRetryWorkerActive { get; }
    /// <summary>Whether retry processing is allowed under guarded or non-exposing recovery coordination.</summary>
    bool CanRunRecovery { get; }
    /// <summary>A token cancelled if the host loses its deletion safety guarantees.</summary>
    CancellationToken RevocationToken { get; }
}
