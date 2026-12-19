using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Identity.Infrastructure.Persistence.Organizations.Create;
using Identity.Infrastructure.Persistence.Users;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Onboarding;

/// <summary>Atomically creates a user, provider identity, initial organization, and owner membership with idempotent replay.</summary>
/// <param name="db">The authentication database context.</param>
/// <param name="timeProvider">The clock used for audit timestamps and idempotency expiry.</param>
internal sealed class OnboardingStore(IdentityDbContext db, TimeProvider timeProvider) : IOnboardingStore
{
    private const string Operation = "onboarding.organizations.v1";

    /// <inheritdoc />
    public async Task<OnboardingResult> CreateAsync(IdentityProfile profile, string organizationName, string idempotencyKey,
        string correlationId, CancellationToken cancellationToken, string? description = null)
    {
        var principalHash = IdempotencyHash.ForPrincipal(profile.Issuer, profile.Subject);
        var requestHash = OrganizationCreationAttempts.HashRequest(organizationName, description);
        var now = timeProvider.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CoreLock.AcquireAsync(db, cancellationToken);

        if (await IdentityAccessStore.IsBlockedAsync(db, profile.Issuer, profile.Subject, cancellationToken))
            throw new IdentityAlreadyRegisteredException();

        var attemptExpiry = await OrganizationCreationAttempts.ValidateAsync(db, principalHash, idempotencyKey,
            organizationName, description, true, timeProvider.GetUtcNow(), cancellationToken);
        var existing = await IdempotencyRecords.FindAsync(db, principalHash, Operation, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            if (!IdempotencyRecords.MatchesRequest(existing, requestHash))
                throw new IdempotencyConflictException();

            var replay = IdempotencyRecords.ReadResponse<OnboardingResult>(existing, "The stored onboarding response is invalid.");
            await transaction.CommitAsync(cancellationToken);
            return replay;
        }

        if (await db.Set<ExternalIdentity>().AnyAsync(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject, cancellationToken))
            throw new IdentityAlreadyRegisteredException();

        var normalizedEmail = profile.Email.ToUpperInvariant();
        if (await db.Set<User>().AnyAsync(x => x.NormalizedEmail == normalizedEmail, cancellationToken))
            throw new EmailAlreadyRegisteredException();

        var userId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var response = new OnboardingResult(userId, organizationId, membershipId);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            EXEC dbo.usp_CreateUserAndOrganization
                @UserId={userId}, @Email={profile.Email},
                @NormalizedEmail={normalizedEmail}, @OrganizationId={organizationId},
                @OrganizationName={organizationName}, @MembershipId={membershipId}, @Description={description};
            """, cancellationToken);

        db.Add(new ExternalIdentity { Id = Guid.NewGuid(), UserId = userId, Issuer = profile.Issuer, Subject = profile.Subject });
        var receipt = IdempotencyRecords.Create(principalHash, Operation, idempotencyKey, requestHash, response, now);
        if (attemptExpiry.HasValue)
            receipt.ExpiresAt = attemptExpiry.Value;
        db.Add(receipt);
        AddAudit("user.created", "user", userId);
        AddAudit("organization.created", "organization", organizationId);
        AddAudit("membership.created", "membership", membershipId);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return response;

        void AddAudit(string action, string targetType, Guid targetId) =>
            db.Add(AuditRecords.ForUser(organizationId, userId, action, targetType, targetId, now, correlationId));
    }
}
