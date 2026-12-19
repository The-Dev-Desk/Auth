using Identity.Application.Authorization;
using Identity.Application.Features.Audit;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Catalog;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Memberships;
using Identity.Infrastructure.Persistence.Organizations;
using Identity.Infrastructure.Persistence.Users;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Persistence;

/// <summary>Integration tests for database-backed read stores and tenant isolation.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseReadStoreTests(DatabaseFixture fixture)
{
    /// <summary>Resolves only currently available people permitted for the requested organization.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuditPeopleRespectTenantScopeAndPermissions()
    {
        var ownerId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var outsiderId = Guid.NewGuid();
        var unavailableId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var otherOrganizationId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var otherMembershipId = Guid.NewGuid();
        var invitationId = Guid.NewGuid();
        var otherInvitationId = Guid.NewGuid();
        await using var db = fixture.CreateContext();
        db.AddRange(
            new User { Id = ownerId, Status = "active", Email = "owner@example.invalid", NormalizedEmail = $"OWNER-{ownerId:N}@EXAMPLE.INVALID" },
            new User { Id = memberId, Status = "active", Email = "member@example.invalid", NormalizedEmail = $"MEMBER-{memberId:N}@EXAMPLE.INVALID" },
            new User { Id = outsiderId, Status = "active", Email = "outside@example.invalid", NormalizedEmail = $"OUTSIDE-{outsiderId:N}@EXAMPLE.INVALID" },
            new User { Id = unavailableId, Status = "disabled", Email = "", NormalizedEmail = "" },
            new Organization { Id = organizationId, Name = "First", Status = "active", OwnerUserId = ownerId },
            new Organization { Id = otherOrganizationId, Name = "Second", Status = "active", OwnerUserId = outsiderId },
            new Membership { Id = Guid.NewGuid(), OrganizationId = organizationId, UserId = ownerId, RoleCode = RoleCodes.Owner, IsActive = true },
            new Membership { Id = membershipId, OrganizationId = organizationId, UserId = memberId, RoleCode = RoleCodes.Member, IsActive = true },
            new Membership { Id = otherMembershipId, OrganizationId = otherOrganizationId, UserId = outsiderId, RoleCode = RoleCodes.Owner, IsActive = true },
            new Membership { Id = Guid.NewGuid(), OrganizationId = organizationId, UserId = unavailableId, RoleCode = RoleCodes.Member, IsActive = false },
            new Invitation { Id = invitationId, OrganizationId = organizationId, Email = "invite@example.invalid", NormalizedEmail = $"INVITE-{invitationId:N}@EXAMPLE.INVALID", RoleCode = RoleCodes.Member, CreatedByUserId = ownerId, TokenHash = new byte[32], Status = "pending", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) },
            new Invitation { Id = otherInvitationId, OrganizationId = otherOrganizationId, Email = "private@example.invalid", NormalizedEmail = $"INVITE-{otherInvitationId:N}@EXAMPLE.INVALID", RoleCode = RoleCodes.Member, CreatedByUserId = outsiderId, TokenHash = new byte[32], Status = "pending", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        await db.SaveChangesAsync();
        var transferId = Guid.NewGuid();
        db.Add(new AuditRecord
        {
            Id = transferId,
            OrganizationId = organizationId,
            ActorType = "user",
            ActorId = ownerId.ToString(),
            Action = "organization.ownership_transferred",
            TargetType = "organization",
            TargetId = organizationId.ToString(),
            AfterJson = $$"""{"ownerUserId":"{{memberId}}"}""",
            OccurredAt = DateTimeOffset.UtcNow,
            CorrelationId = "test",
        });
        await db.SaveChangesAsync();
        var records = new[]
        {
            new AuditRecordDetails(Guid.NewGuid(), "user", ownerId.ToString(), "membership.created", "membership", membershipId.ToString(), DateTimeOffset.UtcNow, null, "test"),
            new AuditRecordDetails(Guid.NewGuid(), "system", "worker", "invitation.expired", "invitation", invitationId.ToString(), DateTimeOffset.UtcNow, null, "test"),
            new AuditRecordDetails(Guid.NewGuid(), "user", outsiderId.ToString(), "membership.created", "membership", otherMembershipId.ToString(), DateTimeOffset.UtcNow, null, "test"),
            new AuditRecordDetails(Guid.NewGuid(), "user", ownerId.ToString(), "invitation.created", "invitation", otherInvitationId.ToString(), DateTimeOffset.UtcNow, null, "test"),
            new AuditRecordDetails(transferId, "user", ownerId.ToString(), "organization.ownership_transferred", "organization", organizationId.ToString(), DateTimeOffset.UtcNow, null, "test"),
            new AuditRecordDetails(Guid.NewGuid(), "user", unavailableId.ToString(), "user.changed", "user", unavailableId.ToString(), DateTimeOffset.UtcNow, null, "test"),
            new AuditRecordDetails(Guid.NewGuid(), "user", "not-a-guid", "membership.removed", "membership", "not-a-guid", DateTimeOffset.UtcNow, null, "test"),
        };
        var reader = new AuditReader(db);
        var resolved = await reader.ResolvePeopleAsync(organizationId, records, true, true, true, CancellationToken.None);
        Assert.Equal("owner@example.invalid", resolved[0].ActorEmail);
        Assert.Equal("member@example.invalid", resolved[0].AffectedEmail);
        Assert.Null(resolved[1].ActorEmail);
        Assert.Equal("invite@example.invalid", resolved[1].AffectedEmail);
        Assert.Null(resolved[2].ActorEmail);
        Assert.Null(resolved[2].AffectedEmail);
        Assert.Null(resolved[3].AffectedEmail);
        Assert.Equal("member@example.invalid", resolved[4].AffectedEmail);
        Assert.Null(resolved[5].ActorEmail);
        Assert.Null(resolved[5].AffectedEmail);
        Assert.Null(resolved[6].ActorEmail);
        Assert.Null(resolved[6].AffectedEmail);

        var restricted = await reader.ResolvePeopleAsync(organizationId, records, true, false, false, CancellationToken.None);
        Assert.Equal("owner@example.invalid", restricted[0].ActorEmail);
        Assert.Null(restricted[0].AffectedEmail);
        Assert.Null(restricted[1].AffectedEmail);
        var invitationsOnly = await reader.ResolvePeopleAsync(organizationId, records, false, false, true, CancellationToken.None);
        Assert.Null(invitationsOnly[0].ActorEmail);
        Assert.Equal("invite@example.invalid", invitationsOnly[1].AffectedEmail);
        Assert.Null(invitationsOnly[3].AffectedEmail);
        var denied = await reader.ResolvePeopleAsync(organizationId, records, false, false, false, CancellationToken.None);
        Assert.All(denied, record => { Assert.Null(record.ActorEmail); Assert.Null(record.AffectedEmail); });

        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
        try
        {
            var runtime = await reader.ResolvePeopleAsync(organizationId, records, true, true, true, CancellationToken.None);
            Assert.Equal("owner@example.invalid", runtime[0].ActorEmail);
            Assert.Equal("member@example.invalid", runtime[0].AffectedEmail);
            Assert.Equal("invite@example.invalid", runtime[1].AffectedEmail);
            Assert.Equal("member@example.invalid", runtime[4].AffectedEmail);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("REVERT");
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Verifies database-backed catalog, user, tenant, membership, invitation, and audit reads with paging and isolation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReadStoresUseDatabaseWithTenantIsolationAndPaging()
    {
        var ownerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var ownerEmail = $"owner+{ownerId:N}@example.invalid";
        var userEmail = $"user+{userId:N}@example.invalid";
        var organizationIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var issuer = $"https://issuer.example.invalid/{Guid.NewGuid():N}";
        const string subject = "Subject";
        await using var db = fixture.CreateContext();
        db.AddRange(
            new User { Id = ownerId, Status = "active", Email = ownerEmail, NormalizedEmail = ownerEmail.ToUpperInvariant() },
            new User { Id = userId, Status = "active", Email = userEmail, NormalizedEmail = userEmail.ToUpperInvariant() },
            new ExternalIdentity { Id = Guid.NewGuid(), UserId = ownerId, Issuer = issuer, Subject = subject });
        foreach (var id in organizationIds)
        {
            db.Add(new Organization { Id = id, Name = "Tenant", Status = "active", OwnerUserId = ownerId });
            db.Add(new Membership { Id = Guid.NewGuid(), OrganizationId = id, UserId = ownerId, RoleCode = RoleCodes.Owner, IsActive = true });
        }
        db.Add(new Membership { Id = Guid.NewGuid(), OrganizationId = organizationIds[0], UserId = userId, RoleCode = RoleCodes.Member, IsActive = true });
        db.Add(new Invitation { Id = Guid.NewGuid(), OrganizationId = organizationIds[0], Email = "invite@example.invalid", NormalizedEmail = "INVITE@EXAMPLE.INVALID", RoleCode = RoleCodes.Member, CreatedByUserId = ownerId, TokenHash = new byte[32], Status = "pending", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        await db.SaveChangesAsync();
        db.Add(new AuditRecord { Id = Guid.NewGuid(), OrganizationId = organizationIds[0], ActorType = "user", ActorId = ownerId.ToString(), Action = "test", TargetType = "user", TargetId = userId.ToString(), OccurredAt = DateTimeOffset.UtcNow, CorrelationId = "test" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var catalog = new CatalogReader(db);
        var roles = await catalog.GetRolesAsync(CancellationToken.None);
        Assert.Equal(DefaultRolePermissions.Catalog.Count, roles.Count);
        Assert.Contains(PermissionCodes.Tenant.UserWrite, roles.Single(x => x.Code == RoleCodes.Owner).Permissions);
        Assert.NotEmpty(await catalog.GetPermissionsAsync(CancellationToken.None));

        var current = new CurrentUserStore(db);
        Assert.Equal(ownerId, (await current.FindAsync(issuer, subject, CancellationToken.None))!.Id);
        Assert.Null(await current.FindAsync(issuer, "subject", CancellationToken.None));
        var firstPage = await current.FindOrganizationsAsync(issuer, subject, null, 1, CancellationToken.None);
        Assert.NotNull(firstPage);
        Assert.Single(firstPage.Items);
        Assert.NotNull(firstPage.NextId);
        var secondPage = await current.FindOrganizationsAsync(issuer, subject, firstPage.NextId, 1, CancellationToken.None);
        Assert.NotNull(secondPage);
        Assert.Single(secondPage.Items);
        Assert.Null(secondPage.NextId);
        Assert.Equal(organizationIds.Order(), firstPage.Items.Concat(secondPage.Items).Select(x => x.Id).Order());
        var sortedFirst = await current.SearchOrganizationsAsync(issuer, subject, "Tenant", null, 1, CancellationToken.None);
        Assert.NotNull(sortedFirst);
        Assert.NotNull(sortedFirst.Next);
        var sortedSecond = await current.SearchOrganizationsAsync(issuer, subject, "Tenant", sortedFirst.Next, 1, CancellationToken.None);
        Assert.NotNull(sortedSecond);
        Assert.Equal(organizationIds.Order(), sortedFirst.Items.Concat(sortedSecond.Items).Select(x => x.Id).Order());
        var byId = await current.SearchOrganizationsAsync(issuer, subject, organizationIds[0].ToString(), null, 10, CancellationToken.None);
        Assert.Equal(organizationIds[0], Assert.Single(byId!.Items).Id);
        Assert.Null(await current.SearchOrganizationsAsync(issuer, "wrong", "", null, 10, CancellationToken.None));

        var authorization = new UserTenantAuthorization(db);
        var access = await authorization.CheckAccessAsync(issuer, subject, organizationIds[0], PermissionCodes.Tenant.UserWrite);
        Assert.Equal(TenantAuthorizationDecision.Granted, access.Decision);
        Assert.True(access.RequiresMfa);
        Assert.Equal(TenantAuthorizationDecision.Inaccessible, (await authorization.CheckAccessAsync(issuer, "subject", organizationIds[0], null)).Decision);
        Assert.Equal(organizationIds[0], (await new OrganizationReader(db).FindAsync(organizationIds[0], CancellationToken.None))!.Id);

        var resources = new TenantUserReader(db);
        var sortedUsers = await resources.SearchUsersAsync(organizationIds[0], "example.invalid", null, 1, CancellationToken.None);
        Assert.Equal(ownerEmail, Assert.Single(sortedUsers.Items).Email);
        Assert.NotNull(sortedUsers.Next);
        var nextSortedUsers = await resources.SearchUsersAsync(organizationIds[0], "example.invalid", sortedUsers.Next, 1, CancellationToken.None);
        Assert.Equal(userEmail, Assert.Single(nextSortedUsers.Items).Email);
        Assert.Single((await resources.SearchUsersAsync(organizationIds[0], "USER+", null, 10, CancellationToken.None)).Items);
        Assert.Empty((await resources.SearchUsersAsync(organizationIds[1], "user+", null, 10, CancellationToken.None)).Items);
        var users = await resources.UsersAsync(organizationIds[0], null, 1, CancellationToken.None);
        Assert.Single(users.Items);
        Assert.NotNull(users.NextId);
        var nextUsers = await resources.UsersAsync(organizationIds[0], users.NextId, 1, CancellationToken.None);
        Assert.Single(nextUsers.Items);
        Assert.Null(nextUsers.NextId);
        Assert.Equal(userEmail, (await resources.UserAsync(organizationIds[0], userId, CancellationToken.None))!.Email);
        Assert.Null(await resources.UserAsync(organizationIds[1], userId, CancellationToken.None));
        var memberships = new MembershipReader(db);
        var firstMembershipPage = await memberships.MembershipsAsync(organizationIds[0], null, 1, CancellationToken.None);
        Assert.Single(firstMembershipPage.Items);
        Assert.NotNull(firstMembershipPage.NextId);
        var nextMembershipPage = await memberships.MembershipsAsync(organizationIds[0], firstMembershipPage.NextId, 1, CancellationToken.None);
        Assert.Single(nextMembershipPage.Items);
        Assert.Null(nextMembershipPage.NextId);
        Assert.NotEqual(firstMembershipPage.Items[0].Id, nextMembershipPage.Items[0].Id);
        Assert.Single((await memberships.MembershipsAsync(organizationIds[1], null, 10, CancellationToken.None)).Items);
        var audit = new AuditReader(db);
        Assert.Single((await audit.AuditAsync(organizationIds[0], null, 10, CancellationToken.None)).Items);
        Assert.Empty((await audit.AuditAsync(organizationIds[1], null, 10, CancellationToken.None)).Items);
        var tiedTime = DateTimeOffset.UtcNow.AddDays(1);
        var tiedIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var newestId = Guid.NewGuid();
        foreach (var (id, occurredAt) in new[] { (tiedIds[0], tiedTime), (tiedIds[1], tiedTime), (newestId, tiedTime.AddMinutes(1)) })
            db.Add(new AuditRecord
            {
                Id = id,
                OrganizationId = organizationIds[0],
                ActorType = "user",
                ActorId = ownerId.ToString(),
                Action = "test",
                TargetType = "user",
                TargetId = userId.ToString(),
                OccurredAt = occurredAt,
                CorrelationId = "test"
            });
        await db.SaveChangesAsync();
        var recentFirst = (await audit.RecentAsync(organizationIds[0], null, 1, null, null, null, CancellationToken.None))!;
        var recentSecond = (await audit.RecentAsync(organizationIds[0], recentFirst.NextId, 1, null, null, null, CancellationToken.None))!;
        var recentThird = (await audit.RecentAsync(organizationIds[0], recentSecond.NextId, 1, null, null, null, CancellationToken.None))!;
        var recentLast = (await audit.RecentAsync(organizationIds[0], recentThird.NextId, 1, null, null, null, CancellationToken.None))!;
        Assert.Equal(newestId, Assert.Single(recentFirst.Items).Id);
        Assert.Equal(tiedIds.Order(), new[] { Assert.Single(recentSecond.Items).Id, Assert.Single(recentThird.Items).Id }.Order());
        Assert.True(Assert.Single(recentLast.Items).OccurredAt < tiedTime);
        Assert.Null(recentLast.NextId);
        Assert.Null(await audit.RecentAsync(organizationIds[1], recentFirst.NextId, 1, null, null, null, CancellationToken.None));
        Assert.Null(await audit.RecentAsync(organizationIds[0], Guid.NewGuid(), 1, null, null, null, CancellationToken.None));
        var bounded = (await audit.RecentAsync(organizationIds[0], null, 10, "test", tiedTime, tiedTime.AddMinutes(1), CancellationToken.None))!;
        Assert.Equal(tiedIds.Order(), bounded.Items.Select(x => x.Id).Order());
        Assert.Empty((await audit.RecentAsync(organizationIds[0], null, 10, "other", null, null, CancellationToken.None))!.Items);
        Assert.Empty((await audit.RecentAsync(organizationIds[0], null, 10, "TEST", null, null, CancellationToken.None))!.Items);
        Assert.Null(await audit.RecentAsync(organizationIds[0], newestId, 1, "test", tiedTime, tiedTime.AddMinutes(1), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => resources.UsersAsync(Guid.Empty, null, 1, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => memberships.MembershipsAsync(organizationIds[0], null, 0, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => audit.AuditAsync(organizationIds[0], null, 101, CancellationToken.None));
        var invitationClock = new TestClock(DateTimeOffset.UtcNow.AddDays(2));
        Assert.Equal("expired", Assert.Single((await new InvitationReader(db, invitationClock).ListAsync(organizationIds[0], null, 10,
            Identity.Application.Features.Invitations.InvitationListView.All, null, null, CancellationToken.None)).Items).Status);
        var otherExpiredId = Guid.NewGuid();
        db.Add(new Invitation { Id = otherExpiredId, OrganizationId = organizationIds[0], Email = "Other@example.invalid", NormalizedEmail = "OTHER@EXAMPLE.INVALID", RoleCode = RoleCodes.Member, CreatedByUserId = ownerId, TokenHash = new byte[32], Status = "expired", ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1) });
        db.Add(new Invitation { Id = Guid.NewGuid(), OrganizationId = organizationIds[1], Email = "Other@example.invalid", NormalizedEmail = "OTHER@EXAMPLE.INVALID", RoleCode = RoleCodes.Member, CreatedByUserId = ownerId, TokenHash = new byte[32], Status = "revoked", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        await db.SaveChangesAsync();
        var invitationReader = new InvitationReader(db, invitationClock);
        var expiredFirst = await invitationReader.ListAsync(organizationIds[0], null, 1, Identity.Application.Features.Invitations.InvitationListView.History, "EXAMPLE.INVALID", "expired", CancellationToken.None);
        var expiredSecond = await invitationReader.ListAsync(organizationIds[0], expiredFirst.NextId, 1, Identity.Application.Features.Invitations.InvitationListView.History, "EXAMPLE.INVALID", "expired", CancellationToken.None);
        Assert.NotNull(expiredFirst.NextId);
        Assert.Equal(2, expiredFirst.Items.Concat(expiredSecond.Items).Select(x => x.Id).Distinct().Count());
        Assert.Contains(expiredFirst.Items.Concat(expiredSecond.Items), x => x.Id == otherExpiredId);
        Assert.Empty((await invitationReader.ListAsync(organizationIds[1], null, 10, Identity.Application.Features.Invitations.InvitationListView.History, "example.invalid", "expired", CancellationToken.None)).Items);
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => now;
    }
}
