using Identity.Application.Features.Memberships;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Memberships;

/// <summary>Starts membership mutation transactions.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class MembershipMutationStore(IdentityDbContext db, TimeProvider timeProvider) : IMembershipMutationStore
{
    /// <inheritdoc />
    public async Task<IMembershipMutationTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new MembershipMutationTransaction(db, transaction, timeProvider);
    }
}
