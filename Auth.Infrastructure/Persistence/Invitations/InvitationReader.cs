using Auth.Application.Features.Invitations;
using Auth.Application.Pagination;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Auth.Infrastructure.Persistence.Pagination;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Invitations;

/// <summary>Reads tenant invitation metadata and presents overdue pending invitations as expired.</summary>
internal sealed class InvitationReader : IInvitationReader
{
    private readonly AuthDbContext db;
    private readonly TimeProvider timeProvider;

    /// <summary>Initializes the tenant invitation reader.</summary>
    /// <param name="db">The authentication database context.</param>
    /// <param name="timeProvider">The clock used to evaluate invitation expiry.</param>
    public InvitationReader(AuthDbContext db, TimeProvider timeProvider) => (this.db, this.timeProvider) = (db, timeProvider);

    /// <inheritdoc />
    public async Task<TenantPage<InvitationMetadata>> ListAsync(Guid organizationId, Guid? after, int pageSize, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, pageSize);

        var now = timeProvider.GetUtcNow();
        var query = db.Set<Invitation>().AsNoTracking().Where(x => x.OrganizationId == organizationId);

        if (after.HasValue)
            query = query.Where(x => x.Id.CompareTo(after.Value) > 0);

        var rows = await query.OrderBy(x => x.Id).Take(pageSize + 1)
            .Select(x => new InvitationMetadata(x.Id, x.Email, x.RoleCode, x.ExpiresAt,
                x.Status == "pending" && x.ExpiresAt <= now ? "expired" : x.Status, x.Version)).ToListAsync(cancellationToken);
        return TenantReadPage.Create(rows, pageSize, x => x.Id);
    }
}
