namespace Identity.Application.Features.Invitations.Prepare;

/// <summary>Checks for an account in the configured invitation connection.</summary>
public interface IInvitationAccountLookup
{
    /// <summary>Determines whether an account is known for an invited email.</summary>
    /// <param name="email">The invited email.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account status.</returns>
    Task<InvitationAccountStatus> FindAsync(string email, CancellationToken cancellationToken);
}

/// <summary>Describes the result of an invitation account lookup.</summary>
public enum InvitationAccountStatus
{
    /// <summary>The lookup could not determine the account status.</summary>
    Unknown,

    /// <summary>An account exists in the configured connection.</summary>
    Existing,

    /// <summary>No account was found in the configured connection.</summary>
    New,

    /// <summary>The invitation was already accepted; authentication is still required for replay.</summary>
    Accepted
}
