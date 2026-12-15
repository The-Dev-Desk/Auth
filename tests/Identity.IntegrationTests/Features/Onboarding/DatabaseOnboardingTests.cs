using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Idempotency;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Organizations;
using Identity.Infrastructure.Persistence.Organizations.Create;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Onboarding;

/// <summary>Verifies SQL-backed onboarding and additional organization creation.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseOnboardingTests(DatabaseFixture fixture)
{
    /// <summary>Verifies registration persists one atomic result and detects conflicting retries.</summary>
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

    private async Task<OnboardingResult> Create(IdentityProfile profile, string name, string key, string correlationId = "test")
    {
        await using var db = fixture.CreateContext();
        return await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, name, key, correlationId, CancellationToken.None);
    }

    private static IdentityProfile Profile() => new("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Test User");
}
