using Auth.Application.Features.Organizations;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Organizations;

/// <summary>Reads active organization details from the authentication database.</summary>
/// <remarks>Initializes the organization reader.</remarks>
/// <param name="db">The authentication database context.</param>
internal sealed class OrganizationReader(AuthDbContext db) : IOrganizationReader
{
    private readonly AuthDbContext db = db;

    /// <inheritdoc />
    public Task<OrganizationDetails?> FindAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.Set<Organization>().AsNoTracking().Where(x => x.Id == organizationId && x.Status == "active")
            .Select(x => new OrganizationDetails(x.Id, x.Name, x.Version)).SingleOrDefaultAsync(cancellationToken);
}
