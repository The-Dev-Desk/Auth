namespace Identity.Application.Features.Invitations.Resend;

/// <summary>Describes the outcome of an invitation resend.</summary>
public enum InvitationResendStatus
{
    /// <summary>A new delivery was queued.</summary>
    Queued,

    /// <summary>An earlier request was replayed.</summary>
    Replayed,

    /// <summary>The actor or invitation is inaccessible.</summary>
    Inaccessible,

    /// <summary>The actor cannot resend this invitation.</summary>
    Forbidden,

    /// <summary>The invitation version changed.</summary>
    PreconditionFailed,

    /// <summary>The invitation is not pending and unexpired.</summary>
    NotPending,

    /// <summary>The recipient already has an active membership.</summary>
    AlreadyMember,

    /// <summary>The invitation was resent too recently.</summary>
    RateLimited,

    /// <summary>The idempotency key was reused for a different request.</summary>
    IdempotencyConflict
}
