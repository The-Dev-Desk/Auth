using Auth.Application.Features.Invitations.Revoke;
using Auth.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Invitations.Revoke;

/// <summary>Starts transactions for invitation revocation and encrypted-secret removal.</summary>
/// <param name="db">The authentication database context.</param>
internal sealed class InvitationRevocationStore(AuthDbContext db) : IInvitationRevocationStore
{
    /// <inheritdoc />
    public async Task<IInvitationRevocationTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new InvitationRevocationTransaction(db, transaction);
    }
}
