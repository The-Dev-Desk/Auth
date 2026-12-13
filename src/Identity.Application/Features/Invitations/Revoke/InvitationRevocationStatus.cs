namespace Identity.Application.Features.Invitations.Revoke;

/// <summary>Describes the outcome of an invitation revocation request.</summary>
public enum InvitationRevocationStatus
{
    /// <summary>The invitation was revoked.</summary>
    Revoked,

    /// <summary>The invitation was already revoked.</summary>
    AlreadyRevoked,

    /// <summary>The invitation is not pending.</summary>
    NotPending,

    /// <summary>The invitation or organization is inaccessible.</summary>
    Inaccessible,

    /// <summary>The actor lacks permission to revoke the invitation.</summary>
    Forbidden,

    /// <summary>The expected version does not match.</summary>
    PreconditionFailed
}
