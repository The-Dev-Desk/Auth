namespace Identity.Application.Features.Invitations.Accept;

/// <summary>Describes the outcome of an invitation acceptance request.</summary>
public enum InvitationAcceptanceStatus
{
    /// <summary>The invitation was accepted.</summary>
    Accepted,

    /// <summary>A previous acceptance was replayed.</summary>
    Replayed,

    /// <summary>The invitation or token is invalid or expired.</summary>
    InvalidOrExpired,

    /// <summary>The identity is already a member.</summary>
    AlreadyMember,

    /// <summary>A concurrent identity registration conflicts with the request.</summary>
    IdentityConflict,

    /// <summary>The verified email is already associated with another identity.</summary>
    EmailAlreadyRegistered,

    /// <summary>Acceptance requires recent strong authentication.</summary>
    MfaRequired
}
