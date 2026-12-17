using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Onboarding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Onboarding;

/// <summary>Verifies onboarding service persistence, concurrency, and audit safeguards.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
public sealed class OnboardingTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Verifies onboarding and retries persist one atomic registration and audit history.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task OnboardingPersistsAndReplaysOneAtomicRegistration()
    {
        var profile = Profile();
        var first = await Create(profile, "First organization", "request-one");
        var replay = await Create(profile, "First organization", "request-one");
        Assert.Equal(first, replay);
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => Create(profile, "Different name", "request-one"));
        await Assert.ThrowsAsync<IdentityAlreadyRegisteredException>(() => Create(profile, "First organization", "request-two"));

        await using var db = CreateContext();
        Assert.Equal(1, await db.Users.CountAsync(x => x.Id == first.UserId));
        Assert.Equal(1, await db.ExternalIdentities.CountAsync(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject && x.UserId == first.UserId));
        Assert.Equal(1, await db.Organizations.CountAsync(x => x.Id == first.OrganizationId && x.OwnerUserId == first.UserId));
        Assert.Equal(1, await db.Memberships.CountAsync(x => x.Id == first.MembershipId && x.RoleCode == "Owner" && x.IsActive));
        Assert.Equal(1, await db.IdempotencyRecords.CountAsync(x => x.Key == "request-one"));
        Assert.Equal(0, await db.IdempotencyRecords.CountAsync(x => x.Key == "request-two"));

        var audit = await db.AuditRecords.Where(x => x.OrganizationId == first.OrganizationId).ToListAsync();
        Assert.Equal(3, audit.Count);
        Assert.All(audit, record => Assert.Equal(first.UserId.ToString(), record.ActorId));
    }

    /// <summary>Verifies concurrent retries return the same registration without duplicate audit entries.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentRetriesReturnTheSameRegistration()
    {
        var profile = Profile();
        var results = await Task.WhenAll(
            Create(profile, "Concurrent organization", "concurrent-key"),
            Create(profile, "Concurrent organization", "concurrent-key"));

        Assert.Equal(results[0], results[1]);
        await using var db = CreateContext();
        Assert.Equal(1, await db.ExternalIdentities.CountAsync(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject));
        Assert.Equal(3, await db.AuditRecords.CountAsync(x => x.OrganizationId == results[0].OrganizationId));
    }

    /// <summary>Verifies concurrent requests with different keys cannot register an identity twice.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentDistinctKeysCannotRegisterTheSameIdentityTwice()
    {
        var profile = Profile();
        var attempts = await Task.WhenAll(
            Record.ExceptionAsync(() => Create(profile, "First", "race-one")),
            Record.ExceptionAsync(() => Create(profile, "Second", "race-two")));

        Assert.Single(attempts, error => error is null);
        Assert.Single(attempts, error => error is IdentityAlreadyRegisteredException);
        await using var db = CreateContext();
        Assert.Equal(1, await db.ExternalIdentities.CountAsync(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject));
    }

    /// <summary>Verifies an audit rejection rolls back the identity, organization, and idempotency record.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuditFailureRollsBackIdentityAndIdempotencyRecord()
    {
        var profile = Profile();
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_user_created CHECK (Action <> 'user.created')", connection))
        {
            await setup.ExecuteNonQueryAsync();
        }
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => Create(profile, "Rollback", "rollback-key"));
            await using var db = CreateContext();
            Assert.False(await db.ExternalIdentities.AnyAsync(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject));
            Assert.False(await db.IdempotencyRecords.AnyAsync(x => x.Key == "rollback-key"));
            Assert.False(await db.Organizations.AnyAsync(x => x.Name == "Rollback"));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_user_created", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    /// <summary>Verifies equal emails from different trusted issuers do not link local accounts.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DistinctIssuersDoNotLinkAccountsByEmail()
    {
        var profile = Profile();
        var other = profile with { Issuer = "https://other.example.invalid/" };
        await Create(profile, "First", "key-one");
        await Assert.ThrowsAsync<EmailAlreadyRegisteredException>(() => Create(other, "Second", "key-two"));
        await using var db = CreateContext();
        Assert.False(await db.ExternalIdentities.AnyAsync(x => x.Issuer == other.Issuer && x.Subject == other.Subject));
    }

    /// <summary>Verifies audit records reject updates, deletion, and runtime truncation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuditRecordsRejectUpdateDeleteAndTruncate()
    {
        var result = await Create(Profile(), "Audit organization", "audit-key");
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE AuditRecords SET Action = 'changed' WHERE OrganizationId = @org",
            "DELETE FROM AuditRecords WHERE OrganizationId = @org"
        })
        {
            await using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("org", result.OrganizationId);
            var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal(51009, error.Number);
        }
        await using var truncate = new SqlCommand("EXECUTE AS USER = 'identity_api_test'; BEGIN TRY TRUNCATE TABLE dbo.AuditRecords; REVERT; END TRY BEGIN CATCH REVERT; THROW; END CATCH", connection);
        await Assert.ThrowsAsync<SqlException>(() => truncate.ExecuteNonQueryAsync());
    }

    private async Task<OnboardingResult> Create(IdentityProfile profile, string organizationName, string key)
    {
        await using var db = CreateContext();
        var service = new OnboardingService(new StaticIdentityProvider(profile), new OnboardingStore(db, TimeProvider.System));
        return await service.CreateOrganizationAsync(profile.Issuer, profile.Subject, organizationName, key, "test-correlation");
    }

    private IdentityDbContext CreateContext() => fixture.CreateContext();

    private static IdentityProfile Profile()
    {
        var id = Guid.NewGuid().ToString("N");
        return new("https://issuer.example.invalid/", id, $"{id}@example.invalid", true, "Test User");
    }

    private sealed class StaticIdentityProvider(IdentityProfile profile) : IIdentityProvider
    {
        /// <inheritdoc />
        public Task<IdentityProfile> GetProfileAsync(string issuer, string subject, CancellationToken cancellationToken) => Task.FromResult(profile);
    }
}
