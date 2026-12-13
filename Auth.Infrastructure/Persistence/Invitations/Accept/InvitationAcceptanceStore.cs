using Auth.Application.Features.Invitations.Accept;
using Auth.Application.Identity;
using Auth.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Invitations.Accept;

/// <summary>Starts invitation acceptance transactions for a trusted identity profile.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class InvitationAcceptanceStore(AuthDbContext db, TimeProvider timeProvider) : IInvitationAcceptanceStore
{
    /// <inheritdoc />
    public async Task<IInvitationAcceptanceTransaction> BeginAsync(IdentityProfile profile, Guid invitationId,
        string correlationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (invitationId == Guid.Empty)
            throw new ArgumentException("The invitation credential is invalid.", nameof(invitationId));

        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new InvitationAcceptanceTransaction(db, transaction, timeProvider, profile, invitationId, correlationId);
    }
}
