using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Application.Identity;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Organizations;
using Identity.Infrastructure.Persistence.Organizations.TransferOwnership;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Organizations;

/// <summary>Verifies transactional ownership transfer invariants and rollback.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class OwnershipTransferTests(DatabaseFixture fixture)
{
    /// <summary>Verifies authorized versioned transfers update owner roles and audit atomically.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task TransferChecksAuthorizationAndVersionThenUpdatesRolesAndAuditAtomically()
    {
        var ownerProfile = Profile();
        var targetProfile = Profile();
        var outsiderProfile = Profile();
        var owner = await Create(ownerProfile);
        var target = await Create(targetProfile);
        await Create(outsiderProfile);
        await AddMember(owner.OrganizationId, target.UserId);

        Assert.Equal(OwnershipTransferStatus.Inaccessible, (await Transfer(outsiderProfile, owner.OrganizationId, target.UserId, 0)).Status);
        Assert.Equal(OwnershipTransferStatus.Forbidden, (await Transfer(targetProfile, owner.OrganizationId, owner.UserId, 0)).Status);
        Assert.Equal(OwnershipTransferStatus.PreconditionFailed, (await Transfer(ownerProfile, owner.OrganizationId, target.UserId, 5)).Status);
        Assert.Equal(OwnershipTransferStatus.AlreadyOwner, (await Transfer(ownerProfile, owner.OrganizationId, owner.UserId, 0)).Status);
        Assert.Equal(OwnershipTransferStatus.InvalidTarget, (await Transfer(ownerProfile, owner.OrganizationId, Guid.NewGuid(), 0)).Status);

        var result = await Transfer(ownerProfile, owner.OrganizationId, target.UserId, 0);
        Assert.Equal(new OwnershipTransferResult(OwnershipTransferStatus.Transferred, 1), result);
        await using var db = CreateContext();
        var organization = await db.Organizations.SingleAsync(x => x.Id == owner.OrganizationId);
        Assert.Equal(target.UserId, organization.OwnerUserId);
        Assert.Equal(1, organization.Version);
        var memberships = await db.Memberships.Where(x => x.OrganizationId == owner.OrganizationId).ToDictionaryAsync(x => x.UserId);
        Assert.Equal(RoleCodes.Admin, memberships[owner.UserId].RoleCode);
        Assert.Equal(RoleCodes.Owner, memberships[target.UserId].RoleCode);
        var audit = await db.AuditRecords.SingleAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "organization.ownership_transferred");
        Assert.Equal(owner.UserId.ToString(), audit.ActorId);
        Assert.Equal("approved transfer", audit.Reason);
        Assert.Contains(owner.UserId.ToString(), audit.BeforeJson);
        Assert.Contains(target.UserId.ToString(), audit.AfterJson);
    }

    /// <summary>Verifies only one concurrent ownership transfer succeeds.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentTransfersCannotBothSucceed()
    {
        var ownerProfile = Profile();
        var owner = await Create(ownerProfile);
        var first = await Create(Profile());
        var second = await Create(Profile());
        await AddMember(owner.OrganizationId, first.UserId);
        await AddMember(owner.OrganizationId, second.UserId);

        var results = await Task.WhenAll(
            Transfer(ownerProfile, owner.OrganizationId, first.UserId, 0),
            Transfer(ownerProfile, owner.OrganizationId, second.UserId, 0));
        Assert.Single(results, x => x.Status == OwnershipTransferStatus.Transferred);
        Assert.Single(results, x => x.Status == OwnershipTransferStatus.Forbidden);
        await using var db = CreateContext();
        var organization = await db.Organizations.SingleAsync(x => x.Id == owner.OrganizationId);
        Assert.Equal(1, organization.Version);
        Assert.Contains(organization.OwnerUserId, new[] { first.UserId, second.UserId });
        Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "organization.ownership_transferred"));
    }

    /// <summary>Verifies the transfer result reports the version actually stored after database triggers run.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task TransferReturnsVersionActuallyStoredAfterProcedure()
    {
        var ownerProfile = Profile();
        var owner = await Create(ownerProfile);
        var target = await Create(Profile());
        await AddMember(owner.OrganizationId, target.UserId);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand($"""
            CREATE TRIGGER dbo.TR_TestOwnershipVersion ON dbo.Organizations AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF UPDATE(OwnerUserId)
                    UPDATE dbo.Organizations SET Version = Version + 7
                    WHERE Id = '{owner.OrganizationId:D}' AND Id IN (SELECT Id FROM inserted);
            END
            """, connection))
        {
            await setup.ExecuteNonQueryAsync();
        }
        try
        {
            var result = await Transfer(ownerProfile, owner.OrganizationId, target.UserId, 0);
            await using var db = CreateContext();
            var organization = await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == owner.OrganizationId);
            Assert.Equal(target.UserId, organization.OwnerUserId);
            Assert.Equal(8, organization.Version);
            Assert.Equal(new OwnershipTransferResult(OwnershipTransferStatus.Transferred, organization.Version), result);
        }
        finally
        {
            await using var cleanup = new SqlCommand("DROP TRIGGER dbo.TR_TestOwnershipVersion", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    /// <summary>Verifies a version overflow rejects the transfer without changing ownership or memberships.</summary>
    /// <param name="overflowingVersion">The owner, target, or organization version to set to its maximum value.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("owner")]
    [InlineData("target")]
    [InlineData("organization")]
    public async Task VersionOverflowThrowsBeforeTransferAndLeavesStateUnchanged(string overflowingVersion)
    {
        var ownerProfile = Profile();
        var owner = await Create(ownerProfile);
        var target = await Create(Profile());
        await AddMember(owner.OrganizationId, target.UserId);
        var ownerVersion = overflowingVersion == "owner" ? long.MaxValue : 0L;
        var targetVersion = overflowingVersion == "target" ? long.MaxValue : 0L;
        var organizationVersion = overflowingVersion == "organization" ? long.MaxValue : 0L;
        await using (var setup = CreateContext())
        {
            await setup.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.Organizations SET Version = {organizationVersion} WHERE Id = {owner.OrganizationId};
                UPDATE dbo.Memberships SET Version = CASE WHEN UserId = {owner.UserId} THEN {ownerVersion} ELSE {targetVersion} END
                    WHERE OrganizationId = {owner.OrganizationId} AND UserId IN ({owner.UserId}, {target.UserId});
                """);
        }

        await Assert.ThrowsAsync<OverflowException>(() => Transfer(ownerProfile, owner.OrganizationId, target.UserId, organizationVersion));
        await using var db = CreateContext();
        var organization = await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == owner.OrganizationId);
        var memberships = await db.Memberships.AsNoTracking().Where(x => x.OrganizationId == owner.OrganizationId).ToDictionaryAsync(x => x.UserId);
        Assert.Equal(owner.UserId, organization.OwnerUserId);
        Assert.Equal(organizationVersion, organization.Version);
        Assert.Equal(RoleCodes.Owner, memberships[owner.UserId].RoleCode);
        Assert.Equal(ownerVersion, memberships[owner.UserId].Version);
        Assert.Equal(RoleCodes.Member, memberships[target.UserId].RoleCode);
        Assert.Equal(targetVersion, memberships[target.UserId].Version);
        Assert.False(await db.AuditRecords.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "organization.ownership_transferred"));
    }

    /// <summary>Verifies failure after the procedure and version read rolls back the complete transfer.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task FailureAfterProcedureAndVersionReadRollsBackTransfer()
    {
        var ownerProfile = Profile();
        var owner = await Create(ownerProfile);
        var target = await Create(Profile());
        await AddMember(owner.OrganizationId, target.UserId);
        await using (var db = CreateContext())
        {
            var service = new OwnershipTransferService(new OwnershipTransferStore(db, new FailingTimeProvider()));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransferAsync(new(ownerProfile.Issuer, ownerProfile.Subject,
                owner.OrganizationId, target.UserId, 0, "approved transfer", "test")));
            Assert.Equal("Clock unavailable.", error.Message);
        }

        await using var verify = CreateContext();
        var organization = await verify.Organizations.AsNoTracking().SingleAsync(x => x.Id == owner.OrganizationId);
        var memberships = await verify.Memberships.AsNoTracking().Where(x => x.OrganizationId == owner.OrganizationId).ToDictionaryAsync(x => x.UserId);
        Assert.Equal(owner.UserId, organization.OwnerUserId);
        Assert.Equal(0, organization.Version);
        Assert.Equal(RoleCodes.Owner, memberships[owner.UserId].RoleCode);
        Assert.Equal(0, memberships[owner.UserId].Version);
        Assert.Equal(RoleCodes.Member, memberships[target.UserId].RoleCode);
        Assert.Equal(0, memberships[target.UserId].Version);
        Assert.False(await verify.AuditRecords.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "organization.ownership_transferred"));
    }

    /// <summary>Verifies audit write rejection rolls back ownership, membership roles, and versions.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task FailureToWriteAuditRollsBackTransfer()
    {
        var ownerProfile = Profile();
        var owner = await Create(ownerProfile);
        var target = await Create(Profile());
        await AddMember(owner.OrganizationId, target.UserId);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_transfer CHECK (Action <> 'organization.ownership_transferred')", connection))
        {
            await setup.ExecuteNonQueryAsync();
        }
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => Transfer(ownerProfile, owner.OrganizationId, target.UserId, 0));
            await using var db = CreateContext();
            var organization = await db.Organizations.SingleAsync(x => x.Id == owner.OrganizationId);
            Assert.Equal(owner.UserId, organization.OwnerUserId);
            Assert.Equal(0, organization.Version);
            var memberships = await db.Memberships.AsNoTracking().Where(x => x.OrganizationId == owner.OrganizationId).ToDictionaryAsync(x => x.UserId);
            Assert.Equal(RoleCodes.Owner, memberships[owner.UserId].RoleCode);
            Assert.Equal(RoleCodes.Member, memberships[target.UserId].RoleCode);
            Assert.Equal(0, memberships[owner.UserId].Version);
            Assert.Equal(0, memberships[target.UserId].Version);
            Assert.False(await db.AuditRecords.AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "organization.ownership_transferred"));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_transfer", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private async Task<OwnershipTransferResult> Transfer(IdentityProfile profile, Guid organization, Guid target, long version)
    {
        await using var db = CreateContext();
        return await new OwnershipTransferService(new OwnershipTransferStore(db, TimeProvider.System))
            .TransferAsync(new(profile.Issuer, profile.Subject, organization, target, version, " approved transfer ", "test"));
    }

    private async Task<OnboardingResult> Create(IdentityProfile profile)
    {
        await using var db = CreateContext();
        return await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Test", Guid.NewGuid().ToString("N"), "test", CancellationToken.None);
    }

    private async Task AddMember(Guid organizationId, Guid userId)
    {
        await using var db = CreateContext();
        db.Memberships.Add(new Membership { Id = Guid.NewGuid(), OrganizationId = organizationId, UserId = userId, RoleCode = RoleCodes.Member, IsActive = true });
        await db.SaveChangesAsync();
    }

    private IdentityDbContext CreateContext() => fixture.CreateContext();
    private static IdentityProfile Profile() => new("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Test User");

}
