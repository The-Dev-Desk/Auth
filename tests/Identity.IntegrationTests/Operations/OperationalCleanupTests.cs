using System.Security.Cryptography;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Operations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Operations;

/// <summary>Integration tests for cleanup of expired idempotency records and invitations.</summary>
/// <param name="fixture">The shared database fixture used to create contexts.</param>
public sealed class OperationalCleanupTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Deletes expired idempotency records in bounded batches while skipping locks and preserving live rows and audits.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ExpiredIdempotencyCleanupIsBoundedSkipsLocksAndPreservesLiveRecordsAndAudit()
    {
        var expiredOne = Guid.NewGuid();
        var expiredTwo = Guid.NewGuid();
        var live = Guid.NewGuid();
        await using var setup = Context();
        setup.IdempotencyRecords.AddRange(Record(expiredOne, DateTimeOffset.UtcNow.AddMinutes(-2)),
            Record(expiredTwo, DateTimeOffset.UtcNow.AddMinutes(-1)), Record(live, DateTimeOffset.UtcNow.AddHours(1)));
        var auditId = Guid.NewGuid();
        setup.AuditRecords.Add(new AuditRecord
        {
            Id = auditId,
            ActorType = "system",
            ActorId = "test",
            Action = "test",
            TargetType = "test",
            TargetId = "test",
            OccurredAt = DateTimeOffset.UtcNow.AddYears(-1),
            CorrelationId = "test"
        });
        await setup.SaveChangesAsync();
        await using var locked = Context();
        await using var transaction = await locked.Database.BeginTransactionAsync();
        await locked.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.IdempotencyRecords WITH (UPDLOCK, ROWLOCK) WHERE Id = {expiredOne}");
        await using var cleanup = Context();
        var store = new OperationalCleanupStore(cleanup);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await store.DeleteExpiredIdempotencyAsync(0, CancellationToken.None));
        Assert.Equal(1, await store.DeleteExpiredIdempotencyAsync(1, CancellationToken.None));
        Assert.True(await cleanup.IdempotencyRecords.AnyAsync(x => x.Id == expiredOne));
        Assert.False(await cleanup.IdempotencyRecords.AnyAsync(x => x.Id == expiredTwo));
        Assert.True(await cleanup.IdempotencyRecords.AnyAsync(x => x.Id == live));
        await transaction.RollbackAsync();
        Assert.Equal(1, await store.DeleteExpiredIdempotencyAsync(1, CancellationToken.None));
        Assert.Equal(0, await store.DeleteExpiredIdempotencyAsync(1, CancellationToken.None));
        Assert.True(await cleanup.IdempotencyRecords.AnyAsync(x => x.Id == live));
        Assert.True(await cleanup.AuditRecords.AnyAsync(x => x.Id == auditId));
    }

    /// <summary>Expires invitations in bounded batches, removes their secrets, and writes one audit per invitation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ExpirationIsBoundedDeletesSecretsAndWritesOneAuditPerInvitation()
    {
        var profile = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        await using var db = Context();
        var owner = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Owner", "expiry-owner", "test", CancellationToken.None);
        var first = Invitation(owner.OrganizationId, owner.UserId, DateTimeOffset.UtcNow.AddMinutes(-2));
        var second = Invitation(owner.OrganizationId, owner.UserId, DateTimeOffset.UtcNow.AddMinutes(-1));
        var third = Invitation(owner.OrganizationId, owner.UserId, DateTimeOffset.UtcNow.AddSeconds(-30));
        var live = Invitation(owner.OrganizationId, owner.UserId, DateTimeOffset.UtcNow.AddHours(1));
        db.Invitations.AddRange(first, second, third, live);
        var messageId = Guid.NewGuid();
        db.OutboxSecrets.Add(new OutboxSecret
        {
            MessageId = messageId,
            OrganizationId = owner.OrganizationId,
            InvitationId = first.Id,
            KeyVersion = "test",
            Nonce = new byte[12],
            Ciphertext = new byte[32],
            Tag = new byte[16],
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        await db.SaveChangesAsync();
        var store = new OperationalCleanupStore(db);
        Assert.Equal(1, await store.ExpireInvitationsAsync(1, CancellationToken.None));
        Assert.False(await db.OutboxSecrets.AnyAsync(x => x.MessageId == messageId));
        Assert.Equal(2, await store.ExpireInvitationsAsync(2, CancellationToken.None));
        Assert.Equal(0, await store.ExpireInvitationsAsync(1, CancellationToken.None));
        var expired = await db.Invitations.AsNoTracking().Where(x => x.Id == first.Id || x.Id == second.Id || x.Id == third.Id).ToArrayAsync();
        Assert.All(expired, x => { Assert.Equal("expired", x.Status); Assert.Equal(1, x.Version); });
        Assert.Equal("pending", (await db.Invitations.AsNoTracking().SingleAsync(x => x.Id == live.Id)).Status);
        Assert.Equal(3, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.expired"));
    }

    /// <summary>Rolls back invitation expiration when the required audit record cannot be written.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ExpirationRollsBackWhenAuditFails()
    {
        var profile = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        await using var db = Context();
        var owner = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Owner", "expiry-rollback", "test", CancellationToken.None);
        var invitation = Invitation(owner.OrganizationId, owner.UserId, DateTimeOffset.UtcNow.AddMinutes(-1));
        db.Invitations.Add(invitation);
        await db.SaveChangesAsync();
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_invitation_expiry CHECK (Action <> 'invitation.expired')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => new OperationalCleanupStore(db).ExpireInvitationsAsync(1, CancellationToken.None));
            Assert.Equal("pending", (await db.Invitations.AsNoTracking().SingleAsync(x => x.Id == invitation.Id)).Status);
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_invitation_expiry", connection);
            await cleanup.ExecuteNonQueryAsync();
            db.ChangeTracker.Clear();
            await new OperationalCleanupStore(db).ExpireInvitationsAsync(100, CancellationToken.None);
        }
    }

    /// <summary>Skips a tenant locked by another transaction and expires its invitation after the lock is released.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ExpirationSkipsLockedTenantUntilItsTransactionCompletes()
    {
        var profile = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        await using var db = Context();
        var owner = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Owner", "expiry-lock", "test", CancellationToken.None);
        var invitation = Invitation(owner.OrganizationId, owner.UserId, DateTimeOffset.UtcNow.AddMinutes(-1));
        db.Invitations.Add(invitation);
        await db.SaveChangesAsync();
        await using var locked = Context();
        await using var transaction = await locked.Database.BeginTransactionAsync();
        await locked.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.Organizations WITH (UPDLOCK, ROWLOCK) WHERE Id = {owner.OrganizationId}");
        Assert.Equal(0, await new OperationalCleanupStore(db).ExpireInvitationsAsync(1, CancellationToken.None));
        await transaction.RollbackAsync();
        Assert.Equal(1, await new OperationalCleanupStore(db).ExpireInvitationsAsync(1, CancellationToken.None));
        Assert.Equal("expired", (await db.Invitations.AsNoTracking().SingleAsync(x => x.Id == invitation.Id)).Status);
    }

    private IdentityDbContext Context() => fixture.CreateContext();
    private static IdempotencyRecord Record(Guid id, DateTimeOffset expiresAt) => new()
    {
        Id = id,
        PrincipalHash = RandomNumberGenerator.GetBytes(32),
        Operation = "cleanup-test",
        Key = id.ToString("N"),
        RequestHash = RandomNumberGenerator.GetBytes(32),
        ResponseJson = "{}",
        ExpiresAt = expiresAt
    };
    private static Invitation Invitation(Guid organizationId, Guid userId, DateTimeOffset expiresAt)
    {
        var id = Guid.NewGuid();
        return new Invitation
        {
            Id = id,
            OrganizationId = organizationId,
            CreatedByUserId = userId,
            Email = $"{id:N}@example.invalid",
            NormalizedEmail = $"{id:N}@EXAMPLE.INVALID",
            RoleCode = "Member",
            TokenHash = RandomNumberGenerator.GetBytes(32),
            Status = "pending",
            ExpiresAt = expiresAt
        };
    }
}
