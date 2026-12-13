using Identity.Application.Features.Organizations.Update;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Organizations.Update;

/// <summary>Starts transactions for audited organization updates and archival.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The clock used to timestamp audit records.</param>
internal sealed class OrganizationUpdateStore(IdentityDbContext db, TimeProvider timeProvider) : IOrganizationUpdateStore
{
    /// <inheritdoc />
    public async Task<IOrganizationUpdateTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new OrganizationUpdateTransaction(db, transaction, timeProvider);
    }
}
