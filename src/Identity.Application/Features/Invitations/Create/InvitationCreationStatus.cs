namespace Identity.Application.Features.Invitations.Create;

/// <summary>Describes the outcome of an invitation creation request.</summary>
public enum InvitationCreationStatus
{
    /// <summary>The invitation was created.</summary>
    Created,

    /// <summary>A previous creation result was replayed.</summary>
    Replayed,

    /// <summary>The organization or actor is inaccessible.</summary>
    Inaccessible,

    /// <summary>The actor is not permitted to create the invitation.</summary>
    Forbidden,

    /// <summary>A matching invitation is already pending.</summary>
    AlreadyPending,

    /// <summary>The recipient is already an active organization member.</summary>
    AlreadyMember,

    /// <summary>The idempotency key was used for a different request.</summary>
    IdempotencyConflict,

    /// <summary>The requested expiration is invalid.</summary>
    InvalidExpiration
}
