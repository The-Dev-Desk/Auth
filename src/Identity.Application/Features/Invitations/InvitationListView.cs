namespace Identity.Application.Features.Invitations;

/// <summary>Specifies which invitation records to include in a list.</summary>
public enum InvitationListView
{
    /// <summary>Include all invitation records.</summary>
    All,

    /// <summary>Include unexpired pending invitations.</summary>
    Pending,

    /// <summary>Include accepted, revoked, and expired invitations.</summary>
    History
}
