using System.Security.Cryptography;
using System.Text;
using Identity.Application.Identity;
using Identity.Application.Validation;
using Identity.Domain;

namespace Identity.Application.Features.Invitations.Accept;

/// <summary>Validates an invitation token and provider identity before acceptance.</summary>
/// <param name="provider">The source of the trusted identity profile.</param>
/// <param name="store">The store that applies invitation acceptance.</param>
/// <param name="timeProvider">The clock used to check expiration.</param>
/// <param name="connectionPolicy">The connection isolation policy, when enterprise SSO is enabled.</param>
public sealed class AcceptInvitationService(IIdentityProvider provider, IInvitationAcceptanceStore store, TimeProvider timeProvider,
    InvitationConnectionPolicy? connectionPolicy = null)
{
    /// <summary>Accepts an invitation for a verified provider identity.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <param name="token">The invitation token supplied by the recipient.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="hasMfa">Whether the identity has the required MFA evidence.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The acceptance result.</returns>
    public async Task<InvitationAcceptanceResult> AcceptAsync(string issuer, string subject, string token, string correlationId, bool hasMfa,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(uri.UserInfo) || Encoding.UTF8.GetByteCount(issuer) > 512)
        {
            throw new ArgumentException("The issuer is invalid.", nameof(issuer));
        }

        if (string.IsNullOrWhiteSpace(subject) || Encoding.UTF8.GetByteCount(subject) > 512)
        {
            throw new ArgumentException("The subject is invalid.", nameof(subject));
        }

        RequestIdentifierValidation.ValidateCorrelationId(correlationId);

        if (!InvitationToken.TryDecode(token, out var invitationId, out var tokenBytes))
        {
            return new(InvitationAcceptanceStatus.InvalidOrExpired);
        }

        try
        {
            var profile = await provider.GetProfileAsync(issuer, subject, cancellationToken);
            VerifiedIdentity.Validate(profile, issuer, subject);

            var tokenHash = SHA256.HashData(tokenBytes!);

            await using var transaction = await store.BeginAsync(profile, invitationId, correlationId, cancellationToken);
            var invitation = await transaction.ReadInvitationAsync(cancellationToken);

            if (invitation is null || !CryptographicOperations.FixedTimeEquals(invitation.TokenHash, tokenHash) ||
                !string.Equals(invitation.NormalizedEmail, profile.Email.ToUpperInvariant(), StringComparison.Ordinal) || !invitation.OrganizationActive)
                return new(InvitationAcceptanceStatus.InvalidOrExpired);

            if (connectionPolicy is not null &&
                !await connectionPolicy.IsAllowedAsync(profile, invitation.OrganizationId, cancellationToken))
                return new(InvitationAcceptanceStatus.InvalidOrExpired);

            var identity = await transaction.ReadIdentityAsync(invitation.OrganizationId, cancellationToken);

            if (!identity.Valid)
                return new(InvitationAcceptanceStatus.InvalidOrExpired);

            var userId = identity.UserId;

            if (invitation.Status == "accepted")
            {
                if (!userId.HasValue || invitation.AcceptedByUserId != userId ||
                    !await transaction.HasMembershipAsync(invitation.OrganizationId, userId.Value, true, cancellationToken))
                    return new(InvitationAcceptanceStatus.InvalidOrExpired);

                return invitation.RoleCode == RoleCodes.Admin && !hasMfa
                    ? new(InvitationAcceptanceStatus.MfaRequired) : new(InvitationAcceptanceStatus.Replayed, invitation.OrganizationId, userId);
            }

            if (invitation.Status != "pending" || invitation.ExpiresAt <= timeProvider.GetUtcNow())
                return new(InvitationAcceptanceStatus.InvalidOrExpired);

            if (invitation.RoleCode == RoleCodes.Admin && !hasMfa)
                return new(InvitationAcceptanceStatus.MfaRequired);

            if (userId.HasValue && await transaction.HasMembershipAsync(invitation.OrganizationId, userId.Value, false, cancellationToken))
                return new(InvitationAcceptanceStatus.AlreadyMember);

            return await transaction.CompleteAsync(invitation, userId, cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(tokenBytes!);
        }
    }
}
