using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Invitations.Accept;

/// <summary>Starts invitation acceptance transactions for a trusted identity profile.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class InvitationAcceptanceStore(IdentityDbContext db, TimeProvider timeProvider) : IInvitationAcceptanceStore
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
