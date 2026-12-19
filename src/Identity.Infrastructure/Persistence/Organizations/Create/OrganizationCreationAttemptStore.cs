using Identity.Application.Features.Organizations.Create;
using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Identity.Infrastructure.Persistence.Users;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Organizations.Create;

/// <summary>Persists recoverable creation attempts in the idempotency store.</summary>
/// <param name="db">The identity database.</param>
/// <param name="clock">The clock used for retention.</param>
internal sealed class OrganizationCreationAttemptStore(IdentityDbContext db, TimeProvider clock) : IOrganizationCreationAttemptStore
{
    /// <inheritdoc />
    public async Task<OrganizationCreationAttempt?> FindAsync(string issuer, string subject, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CoreLock.AcquireAsync(db, cancellationToken);
        await EnsureNotBlockedAsync(issuer, subject, cancellationToken);
        var result = await OrganizationCreationAttempts.FindAsync(db, IdempotencyHash.ForPrincipal(issuer, subject),
            clock.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <inheritdoc />
    public async Task<OrganizationCreationAttemptStartResult> StartAsync(string issuer, string subject, string name, CancellationToken cancellationToken, string? description = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CoreLock.AcquireAsync(db, cancellationToken);
        await EnsureNotBlockedAsync(issuer, subject, cancellationToken);
        var now = clock.GetUtcNow();
        var principal = IdempotencyHash.ForPrincipal(issuer, subject);
        var existing = await OrganizationCreationAttempts.FindAsync(db, principal, now, cancellationToken);
        if (existing is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return new(existing, false);
        }

        var registered = await db.Set<ExternalIdentity>().AnyAsync(
            x => x.Issuer == issuer && x.Subject == subject, cancellationToken);
        var attempt = new OrganizationCreationAttempt(
            OrganizationCreationAttempts.Prefix + Guid.NewGuid().ToString("N"), name, !registered, now.AddDays(30), Description: description);
        db.Add(OrganizationCreationAttempts.Create(principal, attempt, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(attempt, true);
    }

    /// <inheritdoc />
    public async Task<bool> CloseAsync(string issuer, string subject, string key, bool completed, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CoreLock.AcquireAsync(db, cancellationToken);
        await EnsureNotBlockedAsync(issuer, subject, cancellationToken);
        var now = clock.GetUtcNow();
        var principal = IdempotencyHash.ForPrincipal(issuer, subject);
        if (await OrganizationCreationAttempts.IsClosedAsync(db, principal, key, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        var attempt = await OrganizationCreationAttempts.FindAsync(db, principal, now, cancellationToken);
        if (attempt is null || attempt.Key != key)
            return false;
        if (attempt.OrganizationId.HasValue != completed)
            throw new OrganizationCreationAttemptException();

        db.Add(OrganizationCreationAttempts.Close(principal, attempt, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task EnsureNotBlockedAsync(string issuer, string subject, CancellationToken cancellationToken)
    {
        if (await IdentityAccessStore.IsBlockedAsync(db, issuer, subject, cancellationToken))
            throw new OrganizationCreationAttemptException();
    }
}
