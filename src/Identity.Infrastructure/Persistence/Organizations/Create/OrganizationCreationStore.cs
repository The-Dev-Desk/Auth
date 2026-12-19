using Identity.Application.Features.Organizations.Create;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Organizations.Create;

/// <summary>Creates organizations and owner memberships atomically with audited, idempotent responses.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The clock for audit timestamps and idempotency expiry.</param>
internal sealed class OrganizationCreationStore(IdentityDbContext db, TimeProvider timeProvider) : IOrganizationCreationStore
{
    private const string Operation = "organizations.create.v1";

    /// <inheritdoc />
    public async Task<OrganizationCreationResult> CreateAsync(string issuer, string subject, string name, string idempotencyKey,
        string correlationId, CancellationToken cancellationToken, string? description = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CoreLock.AcquireAsync(db, cancellationToken);
        var userId = await (from identity in db.Set<ExternalIdentity>().AsNoTracking()
                            join user in db.Set<User>().AsNoTracking() on identity.UserId equals user.Id
                            where identity.Issuer == issuer && identity.Subject == subject && user.Status == "active"
                            select (Guid?)user.Id).SingleOrDefaultAsync(cancellationToken);

        if (userId is null)
            return new(OrganizationCreationStatus.Inaccessible);

        var principalHash = IdempotencyHash.ForPrincipal(issuer, subject);
        var requestHash = OrganizationCreationAttempts.HashRequest(name, description);
        var attemptExpiry = await OrganizationCreationAttempts.ValidateAsync(db, principalHash, idempotencyKey,
            name, description, false, timeProvider.GetUtcNow(), cancellationToken);
        var existing = await IdempotencyRecords.FindAsync(db, principalHash, Operation, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            if (!IdempotencyRecords.MatchesRequest(existing, requestHash))
                return new(OrganizationCreationStatus.IdempotencyConflict);

            var replay = IdempotencyRecords.ReadResponse<CreatedOrganization>(existing, "The stored organization response is invalid.");
            await transaction.CommitAsync(cancellationToken);
            return new(OrganizationCreationStatus.Replayed, replay);
        }

        var organizationId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var result = new CreatedOrganization(organizationId, membershipId, 0);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            EXEC dbo.usp_CreateOrganization @UserId={userId.Value}, @OrganizationId={organizationId},
                @OrganizationName={name}, @MembershipId={membershipId}, @Description={description};
            """, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var receipt = IdempotencyRecords.Create(principalHash, Operation, idempotencyKey, requestHash, result, now);
        if (attemptExpiry.HasValue)
            receipt.ExpiresAt = attemptExpiry.Value;
        db.Add(receipt);
        AddAudit("organization.created", "organization", organizationId);
        AddAudit("membership.created", "membership", membershipId);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(OrganizationCreationStatus.Created, result);

        void AddAudit(string action, string targetType, Guid targetId) =>
            db.Add(AuditRecords.ForUser(organizationId, userId.Value, action, targetType, targetId, now, correlationId));
    }
}
