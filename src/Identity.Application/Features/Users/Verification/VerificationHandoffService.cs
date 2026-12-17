using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Prepare;
using Identity.Application.Identity;

namespace Identity.Application.Features.Users.Verification;

/// <summary>Issues and resolves protected verification handoffs.</summary>
/// <param name="identities">The trusted identity profile provider.</param>
/// <param name="tickets">The provider of verification tickets.</param>
/// <param name="protector">The verification handoff credential protector.</param>
/// <param name="delivery">The verification email delivery provider.</param>
/// <param name="clock">The clock used for credential expiration.</param>
/// <param name="settings">The verification return and email URLs.</param>
/// <param name="invitations">The optional invitation preparation store.</param>
public sealed class VerificationHandoffService(
    IIdentityProvider identities,
    IVerificationTicketProvider tickets,
    IVerificationHandoffProtector protector,
    IVerificationDeliveryProvider delivery,
    TimeProvider clock,
    VerificationHandoffSettings settings,
    IInvitationPreparationStore? invitations = null)
{
    private const int LifetimeSeconds = 86400;

    /// <summary>Creates and sends a verification link for the authenticated identity.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    /// <param name="invitation">The optional invitation credential.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether a link was issued for a valid unverified account and invitation.</returns>
    public async Task<bool> SendAsync(string issuer, string subject, string? invitation, CancellationToken cancellationToken)
    {
        var profile = await identities.GetProfileAsync(issuer, subject, cancellationToken);
        if (profile.EmailVerified || !await ValidInvitationAsync(invitation, profile.Email, cancellationToken))
            return false;

        var ticket = await tickets.CreateVerificationTicketAsync(issuer, subject, settings.ReturnUrl, LifetimeSeconds, cancellationToken);
        var handoff = new VerificationHandoff(issuer, subject, profile.Email, ticket, invitation,
            clock.GetUtcNow().AddSeconds(LifetimeSeconds));
        var credential = await protector.ProtectAsync(handoff, cancellationToken);
        var link = new UriBuilder(settings.EmailUrl) { Fragment = credential }.Uri;
        await delivery.SendAsync(profile.Email, link, cancellationToken);
        return true;
    }

    /// <summary>Checks a handoff and retrieves its next step from trusted provider state.</summary>
    /// <param name="credential">The handoff credential.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The next step, or null when the handoff is unavailable.</returns>
    public async Task<VerificationHandoffResult?> ResolveAsync(string? credential, CancellationToken cancellationToken)
    {
        var handoff = await protector.UnprotectAsync(credential, cancellationToken);
        if (handoff is null || handoff.ExpiresAt <= clock.GetUtcNow() ||
            !string.Equals(handoff.Issuer, settings.Issuer, StringComparison.Ordinal))
            return null;

        var profile = await identities.GetProfileAsync(handoff.Issuer, handoff.Subject, cancellationToken);
        if (!string.Equals(profile.Email, handoff.Email, StringComparison.OrdinalIgnoreCase) ||
            !await ValidInvitationAsync(handoff.Invitation, profile.Email, cancellationToken))
            return null;

        return profile.EmailVerified
            ? new VerificationHandoffResult(true, null, profile.Subject, profile.Email, handoff.Invitation)
            : new VerificationHandoffResult(false, handoff.Ticket, null, null, null);
    }

    private async Task<bool> ValidInvitationAsync(string? token, string email, CancellationToken cancellationToken)
    {
        if (token is null)
            return true;
        if (invitations is null || !InvitationToken.TryDecode(token, out var id, out var secret))
            return false;

        try
        {
            var invitation = await invitations.FindAsync(id, cancellationToken);
            return invitation is not null && !invitation.AlreadyAccepted &&
                string.Equals(invitation.Email, email, StringComparison.OrdinalIgnoreCase) &&
                CryptographicOperations.FixedTimeEquals(invitation.TokenHash, SHA256.HashData(secret!));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret!);
        }
    }
}

/// <summary>Contains the next step for a validated verification handoff.</summary>
/// <param name="Verified">Whether the provider reports the email verified.</param>
/// <param name="Ticket">The provider URL when verification is still needed.</param>
/// <param name="Subject">The verified provider subject when verification is complete.</param>
/// <param name="Email">The verified email when verification is complete.</param>
/// <param name="Invitation">The invitation credential when verification is complete.</param>
public sealed record VerificationHandoffResult(bool Verified, Uri? Ticket, string? Subject, string? Email, string? Invitation);
