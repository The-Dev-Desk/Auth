using System.Security.Cryptography;
using Identity.Application.Features.Invitations.Accept;

namespace Identity.Application.Features.Invitations.Prepare;

/// <summary>Validates an invitation before providing authentication guidance.</summary>
/// <param name="store">The invitation preparation store.</param>
/// <param name="lookup">The connection-scoped account lookup.</param>
/// <param name="connectionPolicy">The connection isolation policy, when enterprise SSO is enabled.</param>
public sealed class PrepareInvitationService(IInvitationPreparationStore store, IInvitationAccountLookup lookup,
    InvitationConnectionPolicy? connectionPolicy = null)
{
    /// <summary>Validates the secret and checks the account status.</summary>
    /// <param name="token">The invitation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preparation result, or null for an unavailable invitation.</returns>
    public async Task<PreparedInvitation?> PrepareAsync(string? token, CancellationToken cancellationToken)
    {
        if (!InvitationToken.TryDecode(token, out var invitationId, out var secret))
            return null;

        try
        {
            var invitation = await store.FindAsync(invitationId, cancellationToken);
            if (invitation is null || !CryptographicOperations.FixedTimeEquals(invitation.TokenHash, SHA256.HashData(secret!)))
                return null;

            if (invitation.AlreadyAccepted)
            {
                var acceptedConnection = connectionPolicy is null ? null :
                    await connectionPolicy.FindEnterpriseConnectionAsync(invitation.OrganizationId, cancellationToken);
                return new PreparedInvitation(null, InvitationAccountStatus.Accepted, acceptedConnection);
            }

            if (connectionPolicy is not null)
            {
                if (invitation.OrganizationId == Guid.Empty)
                    throw new InvalidOperationException("The invitation has no organization.");
                var connection = await connectionPolicy.FindEnterpriseConnectionAsync(invitation.OrganizationId, cancellationToken);
                if (connection is not null)
                    return new PreparedInvitation(invitation.Email, InvitationAccountStatus.Unknown, connection, invitation.OrganizationName);
            }

            var accountStatus = await lookup.FindAsync(invitation.Email, cancellationToken);
            if (accountStatus == InvitationAccountStatus.Accepted)
                throw new InvalidOperationException("The account lookup returned an invalid status.");
            return new PreparedInvitation(invitation.Email, accountStatus, OrganizationName: invitation.OrganizationName);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret!);
        }
    }
}

/// <summary>Provides authentication guidance for a validated invitation.</summary>
/// <param name="Email">The invited email.</param>
/// <param name="AccountStatus">The account lookup result.</param>
/// <param name="SsoConnection">The active enterprise connection, if available.</param>
/// <param name="OrganizationName">The name of the inviting organization for a pending invitation.</param>
public sealed record PreparedInvitation(string? Email, InvitationAccountStatus AccountStatus, string? SsoConnection = null,
    string? OrganizationName = null);
