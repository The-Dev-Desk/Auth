using Identity.Application.Features.Invitations.Revoke;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Invitations.Revoke;

/// <summary>Starts transactions for invitation revocation and encrypted-secret removal.</summary>
/// <param name="db">The authentication database context.</param>
internal sealed class InvitationRevocationStore(IdentityDbContext db) : IInvitationRevocationStore
{
    /// <inheritdoc />
    public async Task<IInvitationRevocationTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new InvitationRevocationTransaction(db, transaction);
    }
}
