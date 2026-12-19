using Identity.Application.Features.Memberships.ChangeRole;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Memberships;
using Identity.Infrastructure.Persistence.Onboarding;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Memberships;

/// <summary>Verifies transactional membership role changes and delegation rules.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class MembershipRoleChangeTests(DatabaseFixture fixture)
{
    /// <summary>Verifies role changes enforce permission subsets, owner protection, and version checks.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RoleChangesEnforceCurrentPermissionSubsetAndProtectOwnership()
    {
        var ownerProfile = Profile();
        var managerProfile = Profile();
        var targetProfile = Profile();
        var owner = await Create(ownerProfile);
        var manager = await Create(managerProfile);
        var target = await Create(targetProfile);
        await AddMembership(owner.OrganizationId, manager.UserId, RoleCodes.Admin);
        var targetMembership = await AddMembership(owner.OrganizationId, target.UserId, RoleCodes.Member);

        Assert.Equal(MembershipRoleChangeStatus.Inaccessible, (await Change(targetProfile, manager.OrganizationId, targetMembership, RoleCodes.Member, 0)).Status);
        Assert.Equal(MembershipRoleChangeStatus.Forbidden, (await Change(targetProfile, owner.OrganizationId, targetMembership, RoleCodes.Member, 0)).Status);
        Assert.Equal(MembershipRoleChangeStatus.Forbidden, (await Change(targetProfile, owner.OrganizationId, targetMembership, RoleCodes.Admin, 0)).Status);
        Assert.Equal(MembershipRoleChangeStatus.OwnerRoleReserved, (await Change(managerProfile, owner.OrganizationId, targetMembership, RoleCodes.Owner, 0)).Status);
        Assert.Equal(MembershipRoleChangeStatus.OwnerMembershipProtected, (await Change(managerProfile, owner.OrganizationId, owner.MembershipId, RoleCodes.Member, 0)).Status);
        Assert.Equal(MembershipRoleChangeStatus.PreconditionFailed, (await Change(managerProfile, owner.OrganizationId, targetMembership, RoleCodes.Member, 5)).Status);

        Assert.Equal(new MembershipRoleChangeResult(MembershipRoleChangeStatus.Updated, 1), await Change(managerProfile, owner.OrganizationId, targetMembership, RoleCodes.Admin, 0));
        Assert.Equal(new MembershipRoleChangeResult(MembershipRoleChangeStatus.Unchanged, 1), await Change(managerProfile, owner.OrganizationId, targetMembership, RoleCodes.Admin, 1));
        await using var db = CreateContext();
        var membership = await db.Memberships.SingleAsync(x => x.Id == targetMembership);
        Assert.Equal(RoleCodes.Admin, membership.RoleCode);
        Assert.Equal(1, membership.Version);
        Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.role_changed"));
    }

    /// <summary>Verifies role delegation evaluates current database grants rather than seeded defaults.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RoleDelegationUsesPersistedGrantsRatherThanSeedDefaults()
    {
        var ownerProfile = Profile();
        var managerProfile = Profile();
        var targetProfile = Profile();
        var owner = await Create(ownerProfile);
        var manager = await Create(managerProfile);
        var target = await Create(targetProfile);
        await AddMembership(owner.OrganizationId, manager.UserId, RoleCodes.Admin);
        var membershipId = await AddMembership(owner.OrganizationId, target.UserId, RoleCodes.Member);

        await using var db = CreateContext();
        var adminRole = await db.Roles.Where(x => x.Code == RoleCodes.Admin).Select(x => x.Id).SingleAsync();
        var permission = await db.Permissions.Where(x => x.Code == PermissionCodes.Tenant.OrganizationRead).Select(x => x.Id).SingleAsync();
        await db.Database.ExecuteSqlRawAsync("DISABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions");
        try
        {
            await db.RolePermissions.Where(x => x.RoleId == adminRole && x.PermissionId == permission).ExecuteDeleteAsync();
            Assert.Equal(MembershipRoleChangeStatus.Forbidden, (await Change(managerProfile, owner.OrganizationId, membershipId, RoleCodes.Member, 0)).Status);
        }
        finally
        {
            try
            {
                db.RolePermissions.Add(new RolePermission { RoleId = adminRole, PermissionId = permission });
                await db.SaveChangesAsync();
            }
            finally { await db.Database.ExecuteSqlRawAsync("ENABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions"); }
        }
    }

    /// <summary>Verifies a failure after the role-change procedure rolls back membership and audit changes.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task FailureAfterRoleChangeProcedureRollsBackMembershipAndAudit()
    {
        var ownerProfile = Profile();
        var owner = await Create(ownerProfile);
        var target = await Create(Profile());
        var membershipId = await AddMembership(owner.OrganizationId, target.UserId, RoleCodes.Member);

        await using (var db = CreateContext())
        {
            var service = new ChangeMembershipRoleService(new MembershipMutationStore(db, new FailingTimeProvider()));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ChangeAsync(new(ownerProfile.Issuer, ownerProfile.Subject,
                owner.OrganizationId, membershipId, RoleCodes.Admin, 0, "test")));
            Assert.Equal("Clock unavailable.", error.Message);
        }

        await using var verify = CreateContext();
        Assert.True(await verify.Memberships.AsNoTracking().AnyAsync(x => x.Id == membershipId && x.RoleCode == RoleCodes.Member && x.Version == 0));
        Assert.False(await verify.AuditRecords.AsNoTracking().AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.role_changed"));
    }

    private async Task<MembershipRoleChangeResult> Change(IdentityProfile profile, Guid organizationId, Guid membershipId, string role, long version)
    {
        await using var db = CreateContext();
        return await new ChangeMembershipRoleService(new MembershipMutationStore(db, TimeProvider.System))
            .ChangeAsync(new(profile.Issuer, profile.Subject, organizationId, membershipId, role, version, "test"));
    }

    private async Task<OnboardingResult> Create(IdentityProfile profile)
    {
        await using var db = CreateContext();
        return await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Test", Guid.NewGuid().ToString("N"), "test", CancellationToken.None);
    }

    private async Task<Guid> AddMembership(Guid organizationId, Guid userId, string role)
    {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        db.Memberships.Add(new Membership { Id = id, OrganizationId = organizationId, UserId = userId, RoleCode = role, IsActive = true });
        await db.SaveChangesAsync();
        return id;
    }

    private IdentityDbContext CreateContext() => fixture.CreateContext();
    private static IdentityProfile Profile() => new("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Test User");
}
