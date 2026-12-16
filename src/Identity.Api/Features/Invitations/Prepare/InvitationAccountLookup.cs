using Identity.Application.Features.Invitations.Prepare;
using Identity.Application.Identity;
using Identity.Auth0;

namespace Identity.Api.Features.Invitations.Prepare;

/// <summary>Provides a safe fallback when Auth0 account lookup is unavailable.</summary>
/// <param name="provider">The Auth0 provider.</param>
/// <param name="logger">The application logger.</param>
internal sealed class InvitationAccountLookup(Auth0IdentityProvider provider, ILogger<InvitationAccountLookup> logger) : IInvitationAccountLookup
{
    /// <inheritdoc />
    public async Task<InvitationAccountStatus> FindAsync(string email, CancellationToken cancellationToken)
    {
        try
        {
            var status = await provider.FindAsync(email, cancellationToken);
            if (status == InvitationAccountStatus.Unknown)
                logger.LogWarning("Invitation account lookup was unavailable or inconclusive.");
            return status;
        }
        catch (IdentityProviderUnavailableException)
        {
            logger.LogWarning("Invitation account lookup failed because the identity provider was unavailable.");
            return InvitationAccountStatus.Unknown;
        }
    }
}
