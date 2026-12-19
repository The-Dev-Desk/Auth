using System.Text.Json;
using Identity.Application.Features.Audit;
using Identity.Application.Pagination;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Pagination;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Auditing;

/// <summary>Reads tenant-scoped audit records from the database.</summary>
/// <remarks>Initializes the tenant audit reader.</remarks>
/// <param name="db">The authentication database context.</param>
internal sealed class AuditReader(IdentityDbContext db) : IAuditReader
{
    private readonly IdentityDbContext db = db;

    /// <inheritdoc />
    public async Task<TenantPage<AuditRecordDetails>> AuditAsync(Guid organizationId, Guid? after, int pageSize, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, pageSize);

        var query = db.Set<AuditRecord>().AsNoTracking().Where(x => x.OrganizationId == organizationId);

        if (after.HasValue)
            query = query.Where(x => x.Id.CompareTo(after.Value) > 0);

        var rows = await query.OrderBy(x => x.Id).Take(pageSize + 1)
            .Select(x => new AuditRecordDetails(x.Id, x.ActorType, x.ActorId, x.Action, x.TargetType,
                x.TargetId, x.OccurredAt, x.Reason, x.CorrelationId)).ToListAsync(cancellationToken);
        return TenantReadPage.Create(rows, pageSize, x => x.Id);
    }

    /// <inheritdoc />
    public async Task<TenantPage<AuditRecordDetails>?> RecentAsync(Guid organizationId, Guid? after, int pageSize, string? action,
        DateTimeOffset? from, DateTimeOffset? until, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, pageSize);
        var query = db.Set<AuditRecord>().AsNoTracking().Where(x => x.OrganizationId == organizationId);
        if (action is not null)
            query = query.Where(x => EF.Functions.Collate(x.Action, "Latin1_General_100_BIN2") == action);
        if (from.HasValue)
            query = query.Where(x => x.OccurredAt >= from.Value);
        if (until.HasValue)
            query = query.Where(x => x.OccurredAt < until.Value);

        if (after.HasValue)
        {
            var position = await query.Where(x => x.Id == after.Value)
                .Select(x => (DateTimeOffset?)x.OccurredAt).SingleOrDefaultAsync(cancellationToken);
            if (!position.HasValue)
                return null;

            query = query.Where(x => x.OccurredAt < position.Value ||
                (x.OccurredAt == position.Value && x.Id.CompareTo(after.Value) < 0));
        }

        var rows = await query.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id).Take(pageSize + 1)
            .Select(x => new AuditRecordDetails(x.Id, x.ActorType, x.ActorId, x.Action, x.TargetType,
                x.TargetId, x.OccurredAt, x.Reason, x.CorrelationId)).ToListAsync(cancellationToken);
        return TenantReadPage.Create(rows, pageSize, x => x.Id);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditRecordDetails>> ResolvePeopleAsync(Guid organizationId, IReadOnlyList<AuditRecordDetails> records,
        bool includeUsers, bool includeMemberships, bool includeInvitations, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, Math.Max(1, records.Count));
        var userIds = new HashSet<Guid>();
        var affectedUsers = new Dictionary<Guid, Guid>();
        var invitations = new Dictionary<Guid, string>();

        if (includeUsers)
        {
            foreach (var record in records)
            {
                if (record.ActorType == "user" && Guid.TryParse(record.ActorId, out var actorId))
                    userIds.Add(actorId);
                if (record.TargetType == "user" && Guid.TryParse(record.TargetId, out var targetId))
                {
                    affectedUsers[record.Id] = targetId;
                    userIds.Add(targetId);
                }
            }

            var membershipIds = records.Where(x => x.TargetType == "membership" && Guid.TryParse(x.TargetId, out _))
                .Select(x => Guid.Parse(x.TargetId)).Distinct().ToArray();
            if (includeMemberships && membershipIds.Length > 0)
            {
                var members = await db.Set<Membership>().AsNoTracking()
                    .Where(x => x.OrganizationId == organizationId && x.IsActive && membershipIds.Contains(x.Id))
                    .Select(x => new { x.Id, x.UserId }).ToDictionaryAsync(x => x.Id, x => x.UserId, cancellationToken);
                foreach (var record in records.Where(x => x.TargetType == "membership"))
                {
                    if (Guid.TryParse(record.TargetId, out var id) && members.TryGetValue(id, out var userId))
                    {
                        affectedUsers[record.Id] = userId;
                        userIds.Add(userId);
                    }
                }
            }

            var transferIds = records.Where(x => x.Action == "organization.ownership_transferred").Select(x => x.Id).ToArray();
            if (transferIds.Length > 0)
            {
                var transfers = await db.Set<AuditRecord>().AsNoTracking()
                    .Where(x => x.OrganizationId == organizationId && transferIds.Contains(x.Id) && x.AfterJson != null)
                    .Select(x => new { x.Id, x.AfterJson }).ToListAsync(cancellationToken);
                foreach (var transfer in transfers)
                {
                    using var document = JsonDocument.Parse(transfer.AfterJson!);
                    if (document.RootElement.ValueKind == JsonValueKind.Object &&
                        document.RootElement.TryGetProperty("ownerUserId", out var owner) &&
                        owner.ValueKind == JsonValueKind.String && owner.TryGetGuid(out var userId))
                    {
                        affectedUsers[transfer.Id] = userId;
                        userIds.Add(userId);
                    }
                }
            }
        }

        if (includeInvitations)
        {
            var invitationIds = records.Where(x => x.TargetType == "invitation" && Guid.TryParse(x.TargetId, out _))
                .Select(x => Guid.Parse(x.TargetId)).Distinct().ToArray();
            if (invitationIds.Length > 0)
                invitations = await db.Set<Invitation>().AsNoTracking()
                    .Where(x => x.OrganizationId == organizationId && invitationIds.Contains(x.Id) && x.Email != "")
                    .ToDictionaryAsync(x => x.Id, x => x.Email, cancellationToken);
        }

        var emails = new Dictionary<Guid, string>();
        if (userIds.Count > 0)
        {
            var ids = userIds.ToArray();
            emails = await (from membership in db.Set<Membership>().AsNoTracking()
                            join user in db.Set<User>().AsNoTracking() on membership.UserId equals user.Id
                            where membership.OrganizationId == organizationId && membership.IsActive &&
                                ids.Contains(user.Id) && user.Email != ""
                            select new { user.Id, user.Email })
                .ToDictionaryAsync(x => x.Id, x => x.Email, cancellationToken);
        }

        return [.. records.Select(record => record with
        {
            ActorEmail = record.ActorType == "user" && Guid.TryParse(record.ActorId, out var actorId) &&
                emails.TryGetValue(actorId, out var actorEmail) ? actorEmail : null,
            AffectedEmail = affectedUsers.TryGetValue(record.Id, out var userId) && emails.TryGetValue(userId, out var email)
                ? email
                : record.TargetType == "invitation" && Guid.TryParse(record.TargetId, out var invitationId) &&
                    invitations.TryGetValue(invitationId, out var invitationEmail) ? invitationEmail : null,
        })];
    }
}
