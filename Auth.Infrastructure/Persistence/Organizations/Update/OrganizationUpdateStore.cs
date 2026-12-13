using Auth.Application.Features.Organizations.Update;
using Auth.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Organizations.Update;

/// <summary>Starts transactions for audited organization updates and archival.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class OrganizationUpdateStore(AuthDbContext db, TimeProvider timeProvider) : IOrganizationUpdateStore
{
    /// <inheritdoc />
    public async Task<IOrganizationUpdateTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new OrganizationUpdateTransaction(db, transaction, timeProvider);
    }
}
