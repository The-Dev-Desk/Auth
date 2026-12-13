using Auth.Application.Features.Organizations;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Organizations;

/// <summary>Reads active organization details from the authentication database.</summary>
internal sealed class OrganizationReader : IOrganizationReader
{
    private readonly AuthDbContext db;

    /// <summary>Initializes the organization reader.</summary>
    /// <param name="db">The authentication database context.</param>
    public OrganizationReader(AuthDbContext db) => this.db = db;

    /// <inheritdoc />
    public Task<OrganizationDetails?> FindAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.Set<Organization>().AsNoTracking().Where(x => x.Id == organizationId && x.Status == "active")
            .Select(x => new OrganizationDetails(x.Id, x.Name, x.Version)).SingleOrDefaultAsync(cancellationToken);
}
