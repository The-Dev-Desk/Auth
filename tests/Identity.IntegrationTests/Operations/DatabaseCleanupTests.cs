using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Operations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Operations;

/// <summary>Integration tests for bounded database cleanup operations.</summary>
/// <param name="fixture">The shared database fixture used to configure isolated test databases.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseCleanupTests(DatabaseFixture fixture)
{
    /// <summary>Expires eligible records in bounded batches, records audits, and preserves active work.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CleanupExpiresBoundedBatchesAndAuditsWithoutDeletingActiveWork()
    {
        var profile = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "User");
        var connection = new SqlConnectionStringBuilder(fixture.ConnectionString) { InitialCatalog = $"IdentityCleanup_{Guid.NewGuid():N}" };
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlServer(connection.ConnectionString, sql => sql.MigrationsHistoryTable(IdentityDbContext.MigrationsHistoryTable)).Options;
        await using var db = new IdentityDbContext(options);
        await db.Database.MigrateAsync();
        try
        {
            var owner = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Owner", "onboarding", "test", CancellationToken.None);
            db.ChangeTracker.Clear();
            var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
            for (var i = 0; i < ids.Length; i++)
            {
                var email = $"{ids[i]:N}@example.invalid";
                var expires = DateTimeOffset.UtcNow.AddDays(i == 2 ? 1 : -1);
                db.Add(new Invitation { Id = ids[i], OrganizationId = owner.OrganizationId, Email = email, NormalizedEmail = email.ToUpperInvariant(), RoleCode = RoleCodes.Member, CreatedByUserId = owner.UserId, TokenHash = new byte[32], Status = "pending", ExpiresAt = expires });
                db.Add(new OutboxSecret { MessageId = Guid.NewGuid(), OrganizationId = owner.OrganizationId, InvitationId = ids[i], KeyVersion = "test", Nonce = new byte[12], Ciphertext = new byte[32], Tag = new byte[16], ExpiresAt = expires });
            }
            db.Add(new IdempotencyRecord { Id = Guid.NewGuid(), PrincipalHash = new byte[32], Operation = "cleanup", Key = "expired", RequestHash = new byte[32], ResponseJson = "{}", ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1) });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var cleanup = new OperationalCleanupStore(db);
            Assert.Equal(1, await cleanup.DeleteExpiredIdempotencyAsync(1, CancellationToken.None));
            Assert.Equal(1, await cleanup.ExpireInvitationsAsync(1, CancellationToken.None));
            Assert.Equal(1, await cleanup.ExpireInvitationsAsync(1, CancellationToken.None));
            Assert.Equal(0, await cleanup.ExpireInvitationsAsync(1, CancellationToken.None));
            Assert.Equal(2, await db.Set<Invitation>().CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Status == "expired"));
            Assert.Equal(1, await db.Set<OutboxSecret>().CountAsync(x => x.OrganizationId == owner.OrganizationId));
            Assert.Equal(2, await db.Set<AuditRecord>().CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "invitation.expired"));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
