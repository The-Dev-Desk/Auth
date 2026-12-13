using Identity.Application.Features.Organizations;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Organizations;

/// <summary>Reads active organization details from the authentication database.</summary>
/// <remarks>Initializes the organization reader.</remarks>
/// <param name="db">The authentication database context.</param>
internal sealed class OrganizationReader(IdentityDbContext db) : IOrganizationReader
{
    private readonly IdentityDbContext db = db;

    /// <inheritdoc />
    public Task<OrganizationDetails?> FindAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.Set<Organization>().AsNoTracking().Where(x => x.Id == organizationId && x.Status == "active")
            .Select(x => new OrganizationDetails(x.Id, x.Name, x.Version)).SingleOrDefaultAsync(cancellationToken);
}
