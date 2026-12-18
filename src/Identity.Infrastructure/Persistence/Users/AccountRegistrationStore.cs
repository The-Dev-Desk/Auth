using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Features.Users.Current;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Identity.Infrastructure.Persistence.Organizations.Create;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Users;

/// <summary>Atomically registers a verified provider identity without a membership.</summary>
/// <param name="db">The identity database context.</param>
/// <param name="timeProvider">The clock used for audit records.</param>
internal sealed class AccountRegistrationStore(IdentityDbContext db, TimeProvider timeProvider) : IAccountRegistrationStore
{
    /// <inheritdoc />
    public async Task<CurrentUserDetails> RegisterAsync(IdentityProfile profile, string correlationId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CoreLock.AcquireAsync(db, cancellationToken);

        if (await IdentityAccessStore.IsBlockedAsync(db, profile.Issuer, profile.Subject, cancellationToken))
            throw new IdentityAlreadyRegisteredException();

        var existing = await (from identity in db.Set<ExternalIdentity>().AsNoTracking()
                              join user in db.Set<User>().AsNoTracking() on identity.UserId equals user.Id
                              where identity.Issuer == profile.Issuer && identity.Subject == profile.Subject && user.Status == "active"
                              select new CurrentUserDetails(user.Id, user.Email,
                                  db.Set<Organization>().Any(organization => organization.OwnerUserId == user.Id &&
                                      (organization.Status == "active" || organization.Status == "archived"))))
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return existing;
        }

        var attempt = await OrganizationCreationAttempts.FindAsync(db,
            IdempotencyHash.ForPrincipal(profile.Issuer, profile.Subject), timeProvider.GetUtcNow(), cancellationToken);
        if (attempt is { Onboarding: true, OrganizationId: null })
            throw new OrganizationCreationAttemptException();

        var normalizedEmail = profile.Email.ToUpperInvariant();
        if (await db.Set<User>().AnyAsync(user => user.NormalizedEmail == normalizedEmail, cancellationToken))
            throw new EmailAlreadyRegisteredException();

        var userId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            EXEC dbo.usp_CreateStandaloneUser @UserId={userId}, @Email={profile.Email}, @NormalizedEmail={normalizedEmail};
            """, cancellationToken);
        db.Add(new ExternalIdentity { Id = Guid.NewGuid(), UserId = userId, Issuer = profile.Issuer, Subject = profile.Subject });
        db.Add(AuditRecords.ForUser(null, userId, "user.created", "user", userId, timeProvider.GetUtcNow(), correlationId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CurrentUserDetails(userId, profile.Email, false);
    }
}
