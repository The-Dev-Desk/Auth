using Identity.Application.Features.Invitations;
using Identity.Application.Pagination;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Pagination;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Invitations;

/// <summary>Reads tenant invitation metadata and presents overdue pending invitations as expired.</summary>
internal sealed class InvitationReader : IInvitationReader
{
    private readonly IdentityDbContext db;
    private readonly TimeProvider timeProvider;

    /// <summary>Initializes the tenant invitation reader.</summary>
    /// <param name="db">The authentication database context.</param>
    /// <param name="timeProvider">The clock used to evaluate invitation expiry.</param>
    public InvitationReader(IdentityDbContext db, TimeProvider timeProvider) => (this.db, this.timeProvider) = (db, timeProvider);

    /// <inheritdoc />
    public async Task<TenantPage<InvitationMetadata>> ListAsync(Guid organizationId, Guid? after, int pageSize, InvitationListView view,
        string? email, string? status, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, pageSize);

        var now = timeProvider.GetUtcNow();
        var query = db.Set<Invitation>().AsNoTracking().Where(x => x.OrganizationId == organizationId);

        query = view switch
        {
            InvitationListView.All => query,
            InvitationListView.Pending => query.Where(x => x.Status == "pending" && x.ExpiresAt > now),
            InvitationListView.History => query.Where(x => x.Status != "pending" || x.ExpiresAt <= now),
            _ => throw new ArgumentOutOfRangeException(nameof(view))
        };

        if (email is not null)
            query = query.Where(x => EF.Functions.Collate(x.Email, "Latin1_General_100_CI_AS_SC").Contains(email));

        query = status switch
        {
            null => query,
            "pending" => query.Where(x => x.Status == "pending" && x.ExpiresAt > now),
            "expired" => query.Where(x => x.Status == "expired" || (x.Status == "pending" && x.ExpiresAt <= now)),
            "accepted" or "revoked" => query.Where(x => x.Status == status),
            _ => throw new ArgumentOutOfRangeException(nameof(status))
        };

        if (after.HasValue)
            query = query.Where(x => x.Id.CompareTo(after.Value) > 0);

        var rows = await query.OrderBy(x => x.Id).Take(pageSize + 1)
            .Select(x => new InvitationMetadata(x.Id, x.Email, x.RoleCode, x.ExpiresAt,
                x.Status == "pending" && x.ExpiresAt <= now ? "expired" : x.Status, x.Version)).ToListAsync(cancellationToken);
        return TenantReadPage.Create(rows, pageSize, x => x.Id);
    }
}
