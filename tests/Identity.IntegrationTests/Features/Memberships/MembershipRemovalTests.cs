using Identity.Application.Features.Memberships.Remove;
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

/// <summary>Verifies transactional membership removal safeguards.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class MembershipRemovalTests(DatabaseFixture fixture)
{
    /// <summary>Verifies removal permissions, version checks, owner protection, and removal of a final membership.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RemovalEnforcesPermissionsVersionAndOwnerProtection()
    {
        var ownerProfile = Profile();
        var otherProfile = Profile();
        var owner = await Create(ownerProfile);
        var other = await Create(otherProfile);
        var memberId = await AddMembership(owner.OrganizationId, other.UserId, RoleCodes.Member);
        var (singleUserId, membershipId) = await CreateUserWithMembership(owner.OrganizationId);

        Assert.Equal(MembershipRemovalStatus.Forbidden, await Remove(otherProfile, owner.OrganizationId, memberId, 0));
        Assert.Equal(MembershipRemovalStatus.OwnerRemovalProhibited, await Remove(ownerProfile, owner.OrganizationId, owner.MembershipId, 0));
        Assert.Equal(MembershipRemovalStatus.Removed, await Remove(ownerProfile, owner.OrganizationId, membershipId, 0));
        Assert.Equal(MembershipRemovalStatus.PreconditionFailed, await Remove(ownerProfile, owner.OrganizationId, memberId, 1));
        Assert.Equal(MembershipRemovalStatus.Inaccessible, await Remove(ownerProfile, other.OrganizationId, memberId, 0));
        Assert.Equal(MembershipRemovalStatus.Removed, await Remove(ownerProfile, owner.OrganizationId, memberId, 0));

        await using var db = CreateContext();
        Assert.False(await db.Memberships.AnyAsync(x => x.Id == memberId));
        Assert.False(await db.Memberships.AnyAsync(x => x.UserId == singleUserId));
        Assert.True(await db.Users.AnyAsync(x => x.Id == singleUserId));
        Assert.True(await db.Users.AnyAsync(x => x.Id == other.UserId));
        Assert.Equal(2, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.removed"));
    }

    /// <summary>Verifies transactional removal distinguishes member and administrator user-delete grants.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RemovalRequiresUserDeleteForMemberAndAdminInTheTransaction()
    {
        var owner = await Create(Profile());
        var managerProfile = Profile();
        var adminProfile = Profile();
        var manager = await Create(managerProfile);
        var admin = await Create(adminProfile);
        var target = await Create(Profile());
        await AddMembership(owner.OrganizationId, manager.UserId, RoleCodes.Member);
        await AddMembership(owner.OrganizationId, admin.UserId, RoleCodes.Admin);
        var membershipId = await AddMembership(owner.OrganizationId, target.UserId, RoleCodes.Member);

        Assert.Equal(MembershipRemovalStatus.Forbidden, await Remove(managerProfile, owner.OrganizationId, membershipId, 0));
        await using (var before = CreateContext())
        {
            Assert.True(await before.Memberships.AnyAsync(x => x.Id == membershipId));
            Assert.False(await before.AuditRecords.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.removed"));
        }

        Assert.Equal(MembershipRemovalStatus.Removed, await Remove(adminProfile, owner.OrganizationId, membershipId, 0));
        await using var after = CreateContext();
        Assert.False(await after.Memberships.AnyAsync(x => x.Id == membershipId));
        Assert.True(await after.Users.AnyAsync(x => x.Id == target.UserId));
        Assert.True(await after.Memberships.AnyAsync(x => x.OrganizationId == target.OrganizationId && x.UserId == target.UserId));
        var audit = await after.AuditRecords.SingleAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.removed");
        Assert.Equal(admin.UserId.ToString(), audit.ActorId);
        Assert.Equal(membershipId.ToString(), audit.TargetId);
    }

    /// <summary>Verifies removal rechecks persisted user-delete permission within its transaction.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RemovalRechecksCurrentUserDeleteGrantInTheTransaction()
    {
        var owner = await Create(Profile());
        var adminProfile = Profile();
        var admin = await Create(adminProfile);
        var target = await Create(Profile());
        await AddMembership(owner.OrganizationId, admin.UserId, RoleCodes.Admin);
        var membershipId = await AddMembership(owner.OrganizationId, target.UserId, RoleCodes.Member);
        await using var db = CreateContext();
        var roleId = await db.Roles.Where(x => x.Code == RoleCodes.Admin).Select(x => x.Id).SingleAsync();
        var permissionId = await db.Permissions.Where(x => x.Code == PermissionCodes.Tenant.UserDelete).Select(x => x.Id).SingleAsync();
        await db.Database.ExecuteSqlRawAsync("DISABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions");
        try
        {
            Assert.Equal(1, await db.RolePermissions.Where(x => x.RoleId == roleId && x.PermissionId == permissionId).ExecuteDeleteAsync());
            Assert.Equal(MembershipRemovalStatus.Forbidden, await Remove(adminProfile, owner.OrganizationId, membershipId, 0));
            Assert.True(await db.Memberships.AsNoTracking().AnyAsync(x => x.Id == membershipId));
            Assert.False(await db.AuditRecords.AsNoTracking().AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.removed"));
        }
        finally
        {
            try
            {
                if (!await db.RolePermissions.AnyAsync(x => x.RoleId == roleId && x.PermissionId == permissionId))
                {
                    db.RolePermissions.Add(new RolePermission { RoleId = roleId, PermissionId = permissionId });
                    await db.SaveChangesAsync();
                }
            }
            finally { await db.Database.ExecuteSqlRawAsync("ENABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions"); }
        }
        Assert.Equal(MembershipRemovalStatus.Removed, await Remove(adminProfile, owner.OrganizationId, membershipId, 0));
    }

    /// <summary>Verifies concurrent removals can remove both memberships without deleting the user.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentRemovalsCanRemoveBothMemberships()
    {
        var firstProfile = Profile();
        var secondProfile = Profile();
        var first = await Create(firstProfile);
        var second = await Create(secondProfile);
        var (userId, membershipId) = await CreateUserWithMembership(first.OrganizationId);
        var secondMembership = await AddMembership(second.OrganizationId, userId, RoleCodes.Member);

        var outcomes = await Task.WhenAll(
            Remove(firstProfile, first.OrganizationId, membershipId, 0),
            Remove(secondProfile, second.OrganizationId, secondMembership, 0));

        Assert.All(outcomes, outcome => Assert.Equal(MembershipRemovalStatus.Removed, outcome));
        await using var db = CreateContext();
        Assert.False(await db.Memberships.AnyAsync(x => x.UserId == userId));
        Assert.True(await db.Users.AnyAsync(x => x.Id == userId));
    }

    /// <summary>Verifies a failure after the removal procedure rolls back membership and audit changes.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task FailureAfterRemovalProcedureRollsBackMembershipAndAudit()
    {
        var ownerProfile = Profile();
        var owner = await Create(ownerProfile);
        var target = await Create(Profile());
        var membershipId = await AddMembership(owner.OrganizationId, target.UserId, RoleCodes.Member);

        await using (var db = CreateContext())
        {
            var service = new RemoveMembershipService(new MembershipMutationStore(db, new FailingTimeProvider()));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RemoveAsync(new(ownerProfile.Issuer, ownerProfile.Subject,
                owner.OrganizationId, membershipId, 0, "test")));
            Assert.Equal("Clock unavailable.", error.Message);
        }

        await using var verify = CreateContext();
        Assert.True(await verify.Memberships.AsNoTracking().AnyAsync(x => x.Id == membershipId && x.RoleCode == RoleCodes.Member && x.Version == 0));
        Assert.False(await verify.AuditRecords.AsNoTracking().AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.removed"));
    }

    private async Task<MembershipRemovalStatus> Remove(IdentityProfile profile, Guid organizationId, Guid membershipId, long version)
    {
        await using var db = CreateContext();
        return await new RemoveMembershipService(new MembershipMutationStore(db, TimeProvider.System))
            .RemoveAsync(new(profile.Issuer, profile.Subject, organizationId, membershipId, version, "test"));
    }

    private async Task<OnboardingResult> Create(IdentityProfile profile)
    {
        await using var db = CreateContext();
        return await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Test", Guid.NewGuid().ToString("N"), "test", CancellationToken.None);
    }

    private async Task<(Guid UserId, Guid MembershipId)> CreateUserWithMembership(Guid organizationId)
    {
        await using var db = CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var userId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        db.Users.Add(new User { Id = userId, Status = "active", Email = $"{userId:N}@example.invalid", NormalizedEmail = $"{userId:N}@example.invalid".ToUpperInvariant() });
        db.Memberships.Add(new Membership { Id = membershipId, OrganizationId = organizationId, UserId = userId, RoleCode = RoleCodes.Member, IsActive = true });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return (userId, membershipId);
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
