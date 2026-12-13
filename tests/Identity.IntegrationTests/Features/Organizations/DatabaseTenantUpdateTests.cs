using Identity.Application.Features.Memberships.ChangeRole;
using Identity.Application.Features.Memberships.Remove;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Application.Features.Organizations.Update;
using Identity.Application.Features.Users.Update;
using Identity.Application.Identity;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Memberships;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Organizations;
using Identity.Infrastructure.Persistence.Organizations.TransferOwnership;
using Identity.Infrastructure.Persistence.Organizations.Update;
using Identity.Infrastructure.Persistence.Users;
using Identity.Infrastructure.Persistence.Users.Update;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Organizations;

/// <summary>Verifies SQL-backed tenant mutations and atomic audit behavior.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseTenantUpdateTests(DatabaseFixture fixture)
{
    /// <summary>Verifies membership and ownership changes enforce permissions and versions and persist matching audit records.</summary>
    [Fact]
    public async Task MembershipAndOwnershipChangesEnforcePermissionsAndVersions()
    {
        var owner = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), "owner@example.invalid", true, "Owner");
        var target = owner with { Subject = Guid.NewGuid().ToString(), DisplayName = "Target" };
        await using var db = fixture.CreateContext();
        var onboarding = new OnboardingStore(db, TimeProvider.System);
        var first = await onboarding.CreateAsync(owner, "First", "first", "test", CancellationToken.None);
        db.ChangeTracker.Clear();
        var second = await onboarding.CreateAsync(target, "Second", "second", "test", CancellationToken.None);
        db.ChangeTracker.Clear();
        var membershipId = Guid.NewGuid();
        db.Add(new Membership { Id = membershipId, OrganizationId = first.OrganizationId, UserId = second.UserId, RoleCode = RoleCodes.User, IsActive = true });
        db.Add(new Membership { Id = Guid.NewGuid(), OrganizationId = second.OrganizationId, UserId = first.UserId, RoleCode = RoleCodes.User, IsActive = true });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var roles = new ChangeMembershipRoleService(new MembershipMutationStore(db, TimeProvider.System));
        Assert.Equal(MembershipRoleChangeStatus.Forbidden, (await roles.ChangeAsync(new(target.Issuer, target.Subject, first.OrganizationId, membershipId, RoleCodes.Admin, 0, "test"), CancellationToken.None)).Status);
        Assert.Equal(MembershipRoleChangeStatus.OwnerRoleReserved, (await roles.ChangeAsync(new(owner.Issuer, owner.Subject, first.OrganizationId, membershipId, RoleCodes.Owner, 0, "test"), CancellationToken.None)).Status);
        Assert.Equal(MembershipRoleChangeStatus.PreconditionFailed, (await roles.ChangeAsync(new(owner.Issuer, owner.Subject, first.OrganizationId, membershipId, RoleCodes.Admin, 1, "test"), CancellationToken.None)).Status);
        Assert.Equal(MembershipRoleChangeStatus.Updated, (await roles.ChangeAsync(new(owner.Issuer, owner.Subject, first.OrganizationId, membershipId, RoleCodes.Admin, 0, "test"), CancellationToken.None)).Status);
        Assert.Equal(MembershipRoleChangeStatus.Unchanged, (await roles.ChangeAsync(new(owner.Issuer, owner.Subject, first.OrganizationId, membershipId, RoleCodes.Admin, 1, "test"), CancellationToken.None)).Status);

        var removal = new RemoveMembershipService(new MembershipMutationStore(db, TimeProvider.System));
        Assert.Equal(MembershipRemovalStatus.OwnerRemovalProhibited, await removal.RemoveAsync(new(owner.Issuer, owner.Subject, first.OrganizationId, first.MembershipId, 0, "test"), CancellationToken.None));
        var transfer = new OwnershipTransferService(new OwnershipTransferStore(db, TimeProvider.System));
        Assert.Equal(OwnershipTransferStatus.PreconditionFailed, (await transfer.TransferAsync(new(owner.Issuer, owner.Subject, first.OrganizationId, second.UserId, 1, "reason", "test"), CancellationToken.None)).Status);
        Assert.Equal(OwnershipTransferStatus.Transferred, (await transfer.TransferAsync(new(owner.Issuer, owner.Subject, first.OrganizationId, second.UserId, 0, "reason", "test"), CancellationToken.None)).Status);
        Assert.Equal(MembershipRemovalStatus.Removed, await removal.RemoveAsync(new(target.Issuer, target.Subject, first.OrganizationId, first.MembershipId, 1, "test"), CancellationToken.None));
        Assert.Equal(second.UserId, (await db.Set<Organization>().AsNoTracking().SingleAsync(x => x.Id == first.OrganizationId)).OwnerUserId);
        Assert.False(await db.Set<Membership>().AnyAsync(x => x.Id == first.MembershipId));
        Assert.Equal(1, await db.Set<AuditRecord>().CountAsync(x => x.OrganizationId == first.OrganizationId && x.Action == "membership.role_changed"));
        Assert.Equal(1, await db.Set<AuditRecord>().CountAsync(x => x.OrganizationId == first.OrganizationId && x.Action == "organization.ownership_transferred"));
        Assert.Equal(1, await db.Set<AuditRecord>().CountAsync(x => x.OrganizationId == first.OrganizationId && x.Action == "membership.removed"));
    }

    /// <summary>Verifies organization and tenant-user updates recheck permissions and versions and audit atomically.</summary>
    [Fact]
    public async Task MutationsRecheckPermissionsVersionsAndAuditAtomically()
    {
        var owner = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), "owner@example.invalid", true, "Owner");
        var reader = owner with { Subject = Guid.NewGuid().ToString(), DisplayName = "Reader" };
        await using var db = fixture.CreateContext();
        var store = new OnboardingStore(db, TimeProvider.System);
        var first = await store.CreateAsync(owner, "First", "first", "test", CancellationToken.None);
        db.ChangeTracker.Clear();
        var second = await store.CreateAsync(reader, "Second", "second", "test", CancellationToken.None);
        db.ChangeTracker.Clear();
        db.Add(new Membership { Id = Guid.NewGuid(), OrganizationId = first.OrganizationId, UserId = second.UserId, RoleCode = RoleCodes.ReadOnly, IsActive = true });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var organizations = new UpdateOrganizationService(new OrganizationUpdateStore(db, TimeProvider.System));
        Assert.Equal(OrganizationUpdateStatus.Forbidden, (await organizations.RenameAsync(reader.Issuer, reader.Subject, first.OrganizationId, "Blocked", 0, "test", CancellationToken.None)).Status);
        Assert.Equal(OrganizationUpdateStatus.Inaccessible, (await organizations.RenameAsync(owner.Issuer, "unknown", first.OrganizationId, "Blocked", 0, "test", CancellationToken.None)).Status);
        Assert.Equal(OrganizationUpdateStatus.PreconditionFailed, (await organizations.RenameAsync(owner.Issuer, owner.Subject, first.OrganizationId, "New", 1, "test", CancellationToken.None)).Status);
        var updated = await organizations.RenameAsync(owner.Issuer, owner.Subject, first.OrganizationId, "New", 0, "test", CancellationToken.None);
        Assert.Equal(OrganizationUpdateStatus.Updated, updated.Status);
        Assert.Equal(1, updated.Version);
        Assert.Equal(OrganizationUpdateStatus.Unchanged, (await organizations.RenameAsync(owner.Issuer, owner.Subject, first.OrganizationId, "New", 1, "test", CancellationToken.None)).Status);

        var users = new UpdateTenantUserService(new TenantUserUpdateStore(db, TimeProvider.System));
        Assert.Equal(TenantUserUpdateStatus.Forbidden, (await users.UpdateAsync(reader.Issuer, reader.Subject, first.OrganizationId, second.UserId, "Blocked", 0, "test", CancellationToken.None)).Status);
        Assert.Equal(TenantUserUpdateStatus.PreconditionFailed, (await users.UpdateAsync(owner.Issuer, owner.Subject, first.OrganizationId, second.UserId, "Alias", 1, "test", CancellationToken.None)).Status);
        var changed = await users.UpdateAsync(owner.Issuer, owner.Subject, first.OrganizationId, second.UserId, "Alias", 0, "test", CancellationToken.None);
        Assert.Equal(TenantUserUpdateStatus.Updated, changed.Status);
        Assert.Equal(1, changed.User!.Version);
        Assert.Equal(TenantUserUpdateStatus.Unchanged, (await users.UpdateAsync(owner.Issuer, owner.Subject, first.OrganizationId, second.UserId, "Alias", 1, "test", CancellationToken.None)).Status);
        Assert.Equal("Reader", (await db.Set<User>().AsNoTracking().SingleAsync(x => x.Id == second.UserId)).DisplayName);
        Assert.Null((await db.Set<Membership>().AsNoTracking().SingleAsync(x => x.OrganizationId == second.OrganizationId && x.UserId == second.UserId)).TenantDisplayName);
        Assert.Equal(1, await db.Set<AuditRecord>().CountAsync(x => x.OrganizationId == first.OrganizationId && x.Action == "organization.updated"));
        Assert.Equal(1, await db.Set<AuditRecord>().CountAsync(x => x.OrganizationId == first.OrganizationId && x.Action == "user.updated"));
        Assert.DoesNotContain(await db.Set<AuditRecord>().Where(x => x.Action == "user.updated").ToListAsync(), x => x.BeforeJson?.Contains("Alias") == true || x.AfterJson?.Contains("Alias") == true);
    }

    /// <summary>Verifies failed audit preparation rolls back organization rename or archive changes.</summary>
    /// <param name="archive">Whether to exercise archiving rather than renaming.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrganizationUpdateRollsBackWhenAuditPreparationFails(bool archive)
    {
        var owner = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), "owner@example.invalid", true, "Owner");
        Guid organizationId;
        await using (var setup = fixture.CreateContext())
        {
            var created = await new OnboardingStore(setup, TimeProvider.System).CreateAsync(owner, "Original", "key", "test", CancellationToken.None);
            organizationId = created.OrganizationId;
        }

        await using (var db = fixture.CreateContext())
        {
            var service = new UpdateOrganizationService(new OrganizationUpdateStore(db, new FailingTimeProvider()));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => archive
                ? service.ArchiveAsync(owner.Issuer, owner.Subject, organizationId, 0, "test")
                : service.RenameAsync(owner.Issuer, owner.Subject, organizationId, "Changed", 0, "test"));
            Assert.Equal("Clock unavailable.", error.Message);
        }

        await using var verify = fixture.CreateContext();
        var organization = await verify.Set<Organization>().AsNoTracking().SingleAsync(x => x.Id == organizationId);
        Assert.Equal("Original", organization.Name);
        Assert.Equal("active", organization.Status);
        Assert.Equal(0, organization.Version);
        Assert.False(await verify.Set<AuditRecord>().AnyAsync(x => x.OrganizationId == organizationId &&
            (x.Action == "organization.updated" || x.Action == "organization.archived")));
    }
}
