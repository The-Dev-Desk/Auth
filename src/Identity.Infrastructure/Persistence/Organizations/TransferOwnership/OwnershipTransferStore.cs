using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Organizations.TransferOwnership;

/// <summary>Starts ownership-transfer transactions.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class OwnershipTransferStore(IdentityDbContext db, TimeProvider timeProvider) : IOwnershipTransferStore
{
    /// <inheritdoc />
    public async Task<IOwnershipTransferTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new OwnershipTransferTransaction(db, transaction, timeProvider);
    }
}
