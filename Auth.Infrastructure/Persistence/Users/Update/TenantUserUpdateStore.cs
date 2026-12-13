using Auth.Application.Features.Users.Update;
using Auth.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Users.Update;

/// <summary>Starts transactions for tenant-specific user display-name updates.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class TenantUserUpdateStore(AuthDbContext db, TimeProvider timeProvider) : ITenantUserUpdateStore
{
    /// <inheritdoc />
    public async Task<ITenantUserUpdateTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new TenantUserUpdateTransaction(db, transaction, timeProvider);
    }
}
