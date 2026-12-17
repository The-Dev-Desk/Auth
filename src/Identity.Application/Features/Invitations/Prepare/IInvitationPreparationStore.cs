namespace Identity.Application.Features.Invitations.Prepare;

/// <summary>Reads the data required to validate an invitation before authentication.</summary>
public interface IInvitationPreparationStore
{
    /// <summary>Finds a pending unexpired or previously accepted invitation in an active organization.</summary>
    /// <param name="invitationId">The invitation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The invitation data, or null when it is unavailable.</returns>
    Task<InvitationPreparationData?> FindAsync(Guid invitationId, CancellationToken cancellationToken);
}

/// <summary>Contains the data required to validate an invitation.</summary>
/// <param name="Email">The invited email.</param>
/// <param name="TokenHash">The hash of the invitation secret.</param>
/// <param name="AlreadyAccepted">Whether the invitation was already accepted.</param>
/// <param name="OrganizationId">The organization that issued the invitation.</param>
/// <param name="OrganizationName">The organization name.</param>
public sealed record InvitationPreparationData(string Email, byte[] TokenHash, bool AlreadyAccepted = false, Guid OrganizationId = default,
    string? OrganizationName = null);
