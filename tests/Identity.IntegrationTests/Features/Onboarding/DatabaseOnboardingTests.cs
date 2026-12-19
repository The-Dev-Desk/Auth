using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Features.Organizations.Update;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Organizations;
using Identity.Infrastructure.Persistence.Organizations.Create;
using Identity.Infrastructure.Persistence.Organizations.Update;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Onboarding;

/// <summary>Verifies SQL-backed onboarding and additional organization creation.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseOnboardingTests(DatabaseFixture fixture)
{
    /// <summary>Verifies registration persists one atomic result and detects conflicting retries.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RegistrationIsAtomicAndIdempotent()
    {
        var profile = Profile();
        var result = await Create(profile, "First organization", "request-one");
        Assert.Equal(result, await Create(profile, "First organization", "request-one"));
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => Create(profile, "Different name", "request-one"));
        await Assert.ThrowsAsync<IdentityAlreadyRegisteredException>(() => Create(profile, "First organization", "request-two"));

        await using var db = fixture.CreateContext();
        Assert.Single(await db.Set<User>().Where(x => x.Id == result.UserId).ToListAsync());
        Assert.Single(await db.Set<ExternalIdentity>().Where(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject).ToListAsync());
        Assert.Single(await db.Set<Organization>().Where(x => x.Id == result.OrganizationId && x.OwnerUserId == result.UserId).ToListAsync());
        Assert.Single(await db.Set<Membership>().Where(x => x.Id == result.MembershipId && x.RoleCode == "Owner" && x.IsActive).ToListAsync());
        Assert.Single(await db.Set<IdempotencyRecord>().Where(x => x.Key == "request-one" && x.PrincipalHash == IdempotencyHash.ForPrincipal(profile.Issuer, profile.Subject)).ToListAsync());
        Assert.Equal(3, await db.Set<AuditRecord>().CountAsync(x => x.OrganizationId == result.OrganizationId));
    }

    /// <summary>A disabled identity cannot replay onboarding after its access was blocked.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DisabledIdentityCannotReplayOnboarding()
    {
        var profile = Profile();
        var result = await Create(profile, "First organization", "request-one");
        await using var db = fixture.CreateContext();
        await db.Users.Where(x => x.Id == result.UserId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));

        await Assert.ThrowsAsync<IdentityAlreadyRegisteredException>(() => Create(profile, "First organization", "request-one"));
        await Assert.ThrowsAsync<IdentityAlreadyRegisteredException>(() => Create(profile, "Other organization", "request-two"));
    }

    /// <summary>Verifies concurrent retries replay safely and distinct keys cannot duplicate an identity.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentRetriesReplayAndDistinctKeysCannotDuplicateIdentity()
    {
        var retryProfile = Profile();
        var retries = await Task.WhenAll(Create(retryProfile, "Concurrent", "same"), Create(retryProfile, "Concurrent", "same"));
        Assert.Equal(retries[0], retries[1]);

        var raceProfile = Profile();
        var attempts = await Task.WhenAll(
            Record.ExceptionAsync(() => Create(raceProfile, "First", "first")),
            Record.ExceptionAsync(() => Create(raceProfile, "Second", "second")));
        Assert.Single(attempts, x => x is null);
        Assert.Single(attempts, x => x is IdentityAlreadyRegisteredException);
        await using var db = fixture.CreateContext();
        Assert.Equal(1, await db.Set<ExternalIdentity>().CountAsync(x => x.Issuer == raceProfile.Issuer && x.Subject == raceProfile.Subject));
    }

    /// <summary>Verifies an audit write failure rolls back registration entities and idempotency state.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuditWriteFailureRollsBackCoreEntitiesAndIdempotency()
    {
        var profile = Profile();
        await Assert.ThrowsAsync<DbUpdateException>(() => Create(profile, "Rollback", "rollback", new string('x', 65)));
        await using var db = fixture.CreateContext();
        Assert.False(await db.Set<ExternalIdentity>().AnyAsync(x => x.Issuer == profile.Issuer && x.Subject == profile.Subject));
        Assert.False(await db.Set<Organization>().AnyAsync(x => x.Name == "Rollback"));
        var hash = IdempotencyHash.ForPrincipal(profile.Issuer, profile.Subject);
        Assert.False(await db.Set<IdempotencyRecord>().AnyAsync(x => x.PrincipalHash == hash && x.Key == "rollback"));
    }

    /// <summary>Verifies additional organization creation requires the registered identity and supports idempotent retries.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AdditionalOrganizationsAreAuthorizedAndIdempotent()
    {
        var profile = Profile();
        var owner = await Create(profile, "First", "onboarding");
        async Task<OrganizationCreationResult> CreateAdditional(string issuer, string name, string key)
        {
            await using var db = fixture.CreateContext();
            return await new OrganizationCreationStore(db, TimeProvider.System)
                .CreateAsync(issuer, profile.Subject, name, key, "test", CancellationToken.None);
        }

        var results = await Task.WhenAll(CreateAdditional(profile.Issuer, "Second", "request"), CreateAdditional(profile.Issuer, "Second", "request"));
        Assert.Contains(results, x => x.Status == OrganizationCreationStatus.Created);
        Assert.Contains(results, x => x.Status == OrganizationCreationStatus.Replayed);
        Assert.Equal(results[0].Organization, results[1].Organization);
        Assert.Equal(OrganizationCreationStatus.IdempotencyConflict, (await CreateAdditional(profile.Issuer, "Changed", "request")).Status);
        Assert.Equal(OrganizationCreationStatus.Inaccessible, (await CreateAdditional("https://other.invalid/", "Second", "other")).Status);
        await using var db = fixture.CreateContext();
        var organizationId = results[0].Organization!.OrganizationId;
        Assert.True(await db.Set<Membership>().AnyAsync(x => x.OrganizationId == organizationId && x.UserId == owner.UserId && x.RoleCode == "Owner"));
        Assert.Equal(2, await db.Set<AuditRecord>().CountAsync(x => x.OrganizationId == organizationId));
    }

    /// <summary>Recovers an initial creation across devices and fences stale requests after acknowledgement.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RecoverableOnboardingIsPrincipalBoundAndSurvivesConcurrentRetries()
    {
        var profile = Profile();
        async Task<OrganizationCreationAttempt> Start(string name)
        {
            await using var db = fixture.CreateContext();
            return (await new OrganizationCreationAttemptStore(db, TimeProvider.System)
                .StartAsync(profile.Issuer, profile.Subject, name, CancellationToken.None)).Attempt;
        }

        var attempts = await Task.WhenAll(Start("First"), Start("Another"));
        Assert.Equal(attempts[0], attempts[1]);
        var attempt = attempts[0];
        Assert.True(attempt.Onboarding);
        var legacyJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            attempt.Key, attempt.OrganizationName, attempt.Onboarding, attempt.ExpiresAt, attempt.OrganizationId
        }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        await using (var legacyDb = fixture.CreateContext())
        {
            await legacyDb.IdempotencyRecords.Where(x => x.Key == attempt.Key)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.ResponseJson, legacyJson));
        }
        var results = await Task.WhenAll(Create(profile, attempt.OrganizationName, attempt.Key),
            Create(profile, attempt.OrganizationName, attempt.Key));
        Assert.Equal(results[0], results[1]);

        await using var db = fixture.CreateContext();
        var store = new OrganizationCreationAttemptStore(db, TimeProvider.System);
        Assert.Equal(results[0].OrganizationId, (await store.FindAsync(profile.Issuer, profile.Subject, CancellationToken.None))!.OrganizationId);
        Assert.Null(await store.FindAsync(profile.Issuer, Guid.NewGuid().ToString(), CancellationToken.None));
        await Assert.ThrowsAsync<OrganizationCreationAttemptException>(() =>
            store.CloseAsync(profile.Issuer, profile.Subject, attempt.Key, false, CancellationToken.None));
        Assert.True(await store.CloseAsync(profile.Issuer, profile.Subject, attempt.Key, true, CancellationToken.None));
        Assert.True(await store.CloseAsync(profile.Issuer, profile.Subject, attempt.Key, true, CancellationToken.None));
        await Assert.ThrowsAsync<OrganizationCreationAttemptException>(() => Create(profile, attempt.OrganizationName, attempt.Key));
        var second = (await store.StartAsync(profile.Issuer, profile.Subject, attempt.OrganizationName, CancellationToken.None)).Attempt;
        Assert.False(second.Onboarding);
        Assert.NotEqual(attempt.Key, second.Key);
    }

    /// <summary>Preserves descriptions in recoverable attempts and fences mismatched retries for both creation paths.</summary>
    /// <param name="onboarding">Whether the attempt creates the initial organization.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecoverableCreationIncludesDescription(bool onboarding)
    {
        var profile = Profile();
        if (!onboarding)
            await Create(profile, "First", "initial");
        await using var db = fixture.CreateContext();
        var attempts = new OrganizationCreationAttemptStore(db, TimeProvider.System);
        var attempt = (await attempts.StartAsync(profile.Issuer, profile.Subject, "Example", CancellationToken.None, "Shared work")).Attempt;
        Assert.Equal(onboarding, attempt.Onboarding);
        Assert.Equal("Shared work", (await attempts.FindAsync(profile.Issuer, profile.Subject, CancellationToken.None))!.Description);

        if (onboarding)
        {
            var store = new OnboardingStore(db, TimeProvider.System);
            await Assert.ThrowsAsync<OrganizationCreationAttemptException>(() =>
                store.CreateAsync(profile, "Example", attempt.Key, "test", CancellationToken.None));
            var created = await store.CreateAsync(profile, "Example", attempt.Key, "test", CancellationToken.None, "Shared work");
            Assert.Equal("Shared work", (await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == created.OrganizationId)).Description);
            Assert.Equal(created, await store.CreateAsync(profile, "Example", attempt.Key, "test", CancellationToken.None, "Shared work"));
        }
        else
        {
            var store = new OrganizationCreationStore(db, TimeProvider.System);
            await Assert.ThrowsAsync<OrganizationCreationAttemptException>(() =>
                store.CreateAsync(profile.Issuer, profile.Subject, "Example", attempt.Key, "test", CancellationToken.None, "Changed"));
            var created = await store.CreateAsync(profile.Issuer, profile.Subject, "Example", attempt.Key, "test", CancellationToken.None, "Shared work");
            Assert.Equal("Shared work", (await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == created.Organization!.OrganizationId)).Description);
            Assert.Equal(OrganizationCreationStatus.Replayed, (await store.CreateAsync(profile.Issuer, profile.Subject, "Example",
                attempt.Key, "test", CancellationToken.None, "Shared work")).Status);
        }
    }

    /// <summary>Recovers additional creation and rejects cancelled, expired, or modified attempts.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RecoverableAdditionalCreationSupportsCancellationAndExpiry()
    {
        var profile = Profile();
        await Create(profile, "First", "initial");
        await using var db = fixture.CreateContext();
        var attempts = new OrganizationCreationAttemptStore(db, TimeProvider.System);
        var first = (await attempts.StartAsync(profile.Issuer, profile.Subject, "Second", CancellationToken.None)).Attempt;
        Assert.False(first.Onboarding);

        async Task<OrganizationCreationResult> CreateAdditional(string name, string key)
        {
            await using var context = fixture.CreateContext();
            return await new OrganizationCreationStore(context, TimeProvider.System)
                .CreateAsync(profile.Issuer, profile.Subject, name, key, "test", CancellationToken.None);
        }

        await Assert.ThrowsAsync<OrganizationCreationAttemptException>(() => CreateAdditional("Changed", first.Key));
        var created = await Task.WhenAll(CreateAdditional("Second", first.Key), CreateAdditional("Second", first.Key));
        Assert.Equal(created[0].Organization, created[1].Organization);
        Assert.Equal(created[0].Organization!.OrganizationId,
            (await attempts.FindAsync(profile.Issuer, profile.Subject, CancellationToken.None))!.OrganizationId);
        var receipt = await db.IdempotencyRecords.AsNoTracking().SingleAsync(x =>
            x.PrincipalHash == IdempotencyHash.ForPrincipal(profile.Issuer, profile.Subject) &&
            x.Operation == "organizations.create.v1" && x.Key == first.Key);
        Assert.Equal(first.ExpiresAt, receipt.ExpiresAt);
        await using var laterDb = fixture.CreateContext();
        var afterOneDay = await new OrganizationCreationStore(laterDb, new FixedClock(DateTimeOffset.UtcNow.AddHours(25)))
            .CreateAsync(profile.Issuer, profile.Subject, "Second", first.Key, "test", CancellationToken.None);
        Assert.Equal(created[0].Organization, afterOneDay.Organization);
        Assert.Equal(OrganizationCreationStatus.Replayed, afterOneDay.Status);
        Assert.True(await attempts.CloseAsync(profile.Issuer, profile.Subject, first.Key, true, CancellationToken.None));

        var cancelled = (await attempts.StartAsync(profile.Issuer, profile.Subject, "Second", CancellationToken.None)).Attempt;
        Assert.True(await attempts.CloseAsync(profile.Issuer, profile.Subject, cancelled.Key, false, CancellationToken.None));
        await Assert.ThrowsAsync<OrganizationCreationAttemptException>(() => CreateAdditional("Second", cancelled.Key));
        var expired = (await attempts.StartAsync(profile.Issuer, profile.Subject, "Expired", CancellationToken.None)).Attempt;
        await db.IdempotencyRecords.Where(x => x.Key == expired.Key).ExecuteUpdateAsync(
            update => update.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await Assert.ThrowsAsync<OrganizationCreationAttemptException>(() => CreateAdditional("Expired", expired.Key));
    }

    /// <summary>Serializes cancellation with creation so a discarded attempt cannot create an organization later.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CancellationAndCreationCannotBothSucceed()
    {
        var profile = Profile();
        await Create(profile, "First", "initial");
        await using var db = fixture.CreateContext();
        var attempt = (await new OrganizationCreationAttemptStore(db, TimeProvider.System)
            .StartAsync(profile.Issuer, profile.Subject, "Race", CancellationToken.None)).Attempt;

        async Task Cancel()
        {
            await using var context = fixture.CreateContext();
            Assert.True(await new OrganizationCreationAttemptStore(context, TimeProvider.System)
                .CloseAsync(profile.Issuer, profile.Subject, attempt.Key, false, CancellationToken.None));
        }

        async Task CreateAdditional()
        {
            await using var context = fixture.CreateContext();
            var result = await new OrganizationCreationStore(context, TimeProvider.System)
                .CreateAsync(profile.Issuer, profile.Subject, "Race", attempt.Key, "test", CancellationToken.None);
            Assert.Equal(OrganizationCreationStatus.Created, result.Status);
        }

        var outcomes = await Task.WhenAll(Record.ExceptionAsync(Cancel), Record.ExceptionAsync(CreateAdditional));
        Assert.Single(outcomes, exception => exception is null);
        Assert.Single(outcomes, exception => exception is OrganizationCreationAttemptException);
    }

    /// <summary>Confirms the existing restricted API database role can coordinate attempts and creation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RestrictedApiRoleCanUseRecoverableCreation()
    {
        var profile = Profile();
        await using var db = fixture.CreateContext();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
        try
        {
            var attempts = new OrganizationCreationAttemptStore(db, TimeProvider.System);
            var attempt = (await attempts.StartAsync(profile.Issuer, profile.Subject, "Restricted", CancellationToken.None, "Initial description")).Attempt;
            var created = await new OnboardingStore(db, TimeProvider.System)
                .CreateAsync(profile, "Restricted", attempt.Key, "test", CancellationToken.None, "Initial description");
            Assert.Equal(created.OrganizationId, (await attempts.FindAsync(profile.Issuer, profile.Subject, CancellationToken.None))!.OrganizationId);
            Assert.True(await attempts.CloseAsync(profile.Issuer, profile.Subject, attempt.Key, true, CancellationToken.None));
            var additional = await new OrganizationCreationStore(db, TimeProvider.System)
                .CreateAsync(profile.Issuer, profile.Subject, "Additional", "restricted-additional", "test", CancellationToken.None, "Additional description");
            var updated = await new UpdateOrganizationService(new OrganizationUpdateStore(db, TimeProvider.System))
                .RenameAsync(profile.Issuer, profile.Subject, additional.Organization!.OrganizationId, "Additional", 0, "test", CancellationToken.None, "Updated description");
            Assert.Equal(OrganizationUpdateStatus.Updated, updated.Status);
            Assert.Equal("Updated description", (await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == additional.Organization.OrganizationId)).Description);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("REVERT");
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<OnboardingResult> Create(IdentityProfile profile, string name, string key, string correlationId = "test")
    {
        await using var db = fixture.CreateContext();
        return await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, name, key, correlationId, CancellationToken.None);
    }

    private static IdentityProfile Profile() => new("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Test User");

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => now;
    }
}
