using Identity.Application.Authorization;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Users;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Users;

/// <summary>Verifies database-backed tenant authorization uses current identity and membership state.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class UserTenantAuthorizationTests(DatabaseFixture fixture)
{
    /// <summary>Blocks only the matching disabled provider identity and permits unregistered identities.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task IdentityAccessTracksCurrentStatusAndExactProviderIdentity()
    {
        var profile = Profile() with { Subject = $"auth0|CaseSensitive-{Guid.NewGuid():N}" };
        var registered = await Create(profile);
        await using var db = CreateContext();
        var access = new IdentityAccessStore(db);

        Assert.False(await access.IsBlockedAsync(profile.Issuer, profile.Subject, CancellationToken.None));
        await db.Users.Where(x => x.Id == registered.UserId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        Assert.True(await access.IsBlockedAsync(profile.Issuer, profile.Subject, CancellationToken.None));
        Assert.False(await access.IsBlockedAsync("https://other.example.invalid/", profile.Subject, CancellationToken.None));
        Assert.False(await access.IsBlockedAsync(profile.Issuer, profile.Subject.ToUpperInvariant(), CancellationToken.None));
        Assert.False(await access.IsBlockedAsync(profile.Issuer, "unknown", CancellationToken.None));
    }

    /// <summary>Verifies authorization rechecks issuer, identity, membership activity, and persisted grants.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RechecksIdentityMembershipStatusAndPersistedPermissions()
    {
        var firstProfile = Profile();
        var secondProfile = Profile();
        var first = await Create(firstProfile);
        var second = await Create(secondProfile);
        await using var db = CreateContext();
        var authorization = new UserTenantAuthorization(db);

        Assert.Equal(TenantAuthorizationDecision.Granted, await Check(firstProfile, first.OrganizationId, PermissionCodes.Tenant.UserWrite));
        Assert.Equal(TenantAuthorizationDecision.Inaccessible, await Check(firstProfile, second.OrganizationId, PermissionCodes.Tenant.OrganizationRead));
        Assert.Equal(TenantAuthorizationDecision.Inaccessible, await Check(firstProfile with { Issuer = "https://other.example.invalid/" }, first.OrganizationId, PermissionCodes.Tenant.OrganizationRead));
        Assert.Equal(TenantAuthorizationDecision.Inaccessible, await Check(firstProfile with { Subject = "unknown" }, first.OrganizationId, PermissionCodes.Tenant.OrganizationRead));
        await Assert.ThrowsAsync<ArgumentException>(() => Check(firstProfile, first.OrganizationId, "platform.organization.read"));

        var membershipId = Guid.NewGuid();
        db.Memberships.Add(new Membership
        {
            Id = membershipId,
            OrganizationId = second.OrganizationId,
            UserId = first.UserId,
            RoleCode = RoleCodes.Member,
            IsActive = true
        });
        await db.SaveChangesAsync();
        Assert.Equal(TenantAuthorizationDecision.Forbidden, await Check(firstProfile, second.OrganizationId, PermissionCodes.Tenant.UserRead));
        Assert.Equal(TenantAuthorizationDecision.Forbidden, await Check(firstProfile, second.OrganizationId, PermissionCodes.Tenant.MembershipRead));
        Assert.Equal(TenantAuthorizationDecision.Forbidden, await Check(firstProfile, second.OrganizationId, PermissionCodes.Tenant.UserWrite));

        await db.Memberships.Where(x => x.Id == membershipId).ExecuteUpdateAsync(set => set.SetProperty(x => x.IsActive, false));
        Assert.Equal(TenantAuthorizationDecision.Inaccessible, await Check(firstProfile, second.OrganizationId, PermissionCodes.Tenant.UserRead));
        await db.Memberships.Where(x => x.Id == membershipId).ExecuteUpdateAsync(set => set.SetProperty(x => x.IsActive, true).SetProperty(x => x.RoleCode, RoleCodes.Admin));
        Assert.Equal(TenantAuthorizationDecision.Granted, await Check(firstProfile, second.OrganizationId, PermissionCodes.Tenant.UserWrite));

        var roleId = await db.Roles.Where(x => x.Code == RoleCodes.Admin).Select(x => x.Id).SingleAsync();
        var permissionId = await db.Permissions.Where(x => x.Code == PermissionCodes.Tenant.UserWrite).Select(x => x.Id).SingleAsync();
        await db.Database.ExecuteSqlRawAsync("DISABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions");
        try
        {
            await db.RolePermissions.Where(x => x.RoleId == roleId && x.PermissionId == permissionId).ExecuteDeleteAsync();
            Assert.Equal(TenantAuthorizationDecision.Forbidden, await Check(firstProfile, second.OrganizationId, PermissionCodes.Tenant.UserWrite));
        }
        finally
        {
            try
            {
                db.RolePermissions.Add(new RolePermission { RoleId = roleId, PermissionId = permissionId });
                await db.SaveChangesAsync();
            }
            finally { await db.Database.ExecuteSqlRawAsync("ENABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions"); }
        }

        await db.Users.Where(x => x.Id == first.UserId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        Assert.Equal(TenantAuthorizationDecision.Inaccessible, await Check(firstProfile, second.OrganizationId, PermissionCodes.Tenant.UserRead));
        await db.Users.Where(x => x.Id == first.UserId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "active"));
        await db.Organizations.Where(x => x.Id == second.OrganizationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "archived"));
        Assert.Equal(TenantAuthorizationDecision.Inaccessible, await Check(firstProfile, second.OrganizationId, PermissionCodes.Tenant.UserRead));

        async Task<TenantAuthorizationDecision> Check(IdentityProfile profile, Guid organizationId, string permission) =>
            (await authorization.CheckAccessAsync(profile.Issuer, profile.Subject, organizationId, permission)).Decision;
    }

    private async Task<OnboardingResult> Create(IdentityProfile profile)
    {
        await using var db = CreateContext();
        var store = new OnboardingStore(db, TimeProvider.System);
        return await store.CreateAsync(profile, "Test organization", Guid.NewGuid().ToString("N"), "test", CancellationToken.None);
    }

    private IdentityDbContext CreateContext() => fixture.CreateContext();

    private static IdentityProfile Profile() => new("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Test User");
}
