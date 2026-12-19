using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Identity.Api.Http;
using Identity.Application.Authorization;
using Identity.Contracts.V1.Audit;
using Identity.Contracts.V1.Memberships;
using Identity.Contracts.V1.Pagination;
using Identity.Contracts.V1.Users;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using CreateOrganizationResponse = Identity.Contracts.V1.Onboarding.CreateOrganizationResponse;

namespace Identity.IntegrationTests.Features.Memberships;

/// <summary>Verifies membership HTTP mutations and tenant authorization.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class MembershipHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Verifies chronological audit paging and rejects invalid continuation records.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuditCanPageFromNewestAndRejectInvalidCursors()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, "audit-order", "Audit org");
        var organization = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;

        using var firstResponse = await GetTenant(client, "/v1/audit-records?sort=recent&pageSize=1", "Bearer", token, organization.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        var first = (await firstResponse.Content.ReadFromJsonAsync<PageResponse<AuditRecordResponse>>())!;
        Assert.NotNull(first.NextCursor);
        using var secondResponse = await GetTenant(client, $"/v1/audit-records?sort=recent&pageSize=1&cursor={first.NextCursor}", "Bearer", token, organization.OrganizationId);
        var second = (await secondResponse.Content.ReadFromJsonAsync<PageResponse<AuditRecordResponse>>())!;
        Assert.True(Assert.Single(first.Items).OccurredAt >= Assert.Single(second.Items).OccurredAt);
        Assert.NotEqual(first.Items[0].Id, second.Items[0].Id);
        using var invalid = await GetTenant(client, $"/v1/audit-records?sort=recent&cursor={CursorPagination.Encode(Guid.NewGuid())}", "Bearer", token, organization.OrganizationId);
        using var invalidSort = await GetTenant(client, "/v1/audit-records?sort=invalid", "Bearer", token, organization.OrganizationId);
        using var filtered = await GetTenant(client, "/v1/audit-records?sort=recent&action=organization.created&from=2000-01-01T00%3A00%3A00Z&until=2100-01-01T00%3A00%3A00Z", "Bearer", token, organization.OrganizationId);
        var filteredPage = (await filtered.Content.ReadFromJsonAsync<PageResponse<AuditRecordResponse>>())!;
        Assert.Equal("organization.created", Assert.Single(filteredPage.Items).Action);
        using var reversed = await GetTenant(client, "/v1/audit-records?sort=recent&from=2100-01-01T00%3A00%3A00Z&until=2000-01-01T00%3A00%3A00Z", "Bearer", token, organization.OrganizationId);
        using var noZone = await GetTenant(client, "/v1/audit-records?sort=recent&from=2026-01-01T00%3A00%3A00", "Bearer", token, organization.OrganizationId);
        using var missingSort = await GetTenant(client, "/v1/audit-records?action=organization.created", "Bearer", token, organization.OrganizationId);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidSort.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noZone.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingSort.StatusCode);
    }

    /// <summary>Exposes activity emails only when the viewer has the corresponding read permissions.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuditPersonEmailsRequireTheirSeparatePermissions()
    {
        using var key = RSA.Create(2048);
        const string email = "audit-owner@example.invalid";
        using var factory = CreateFactory(key, new FakeIdentityProvider { Email = email });
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var created = await Send(client, token, "audit-person", "Audit org");
        var organization = (await created.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        using var response = await GetTenant(client, "/v1/audit-records?sort=recent", "Bearer", token, organization.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var records = (await response.Content.ReadFromJsonAsync<PageResponse<AuditRecordResponse>>())!.Items;
        var membership = Assert.Single(records, x => x.Action == "membership.created");
        Assert.Equal(email, membership.ActorEmail);
        Assert.Equal(email, membership.AffectedEmail);

        using var restrictedFactory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IUserTenantAuthorization>();
            services.AddSingleton<IUserTenantAuthorization>(new AuditOnlyAuthorization());
        }));
        using var restrictedClient = CreateClient(restrictedFactory);
        using var restrictedResponse = await GetTenant(restrictedClient, "/v1/audit-records?sort=recent", "Bearer", token, organization.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, restrictedResponse.StatusCode);
        var restricted = (await restrictedResponse.Content.ReadFromJsonAsync<PageResponse<AuditRecordResponse>>())!.Items;
        Assert.All(restricted, record => { Assert.Null(record.ActorEmail); Assert.Null(record.AffectedEmail); });

        using var usersOnlyFactory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IUserTenantAuthorization>();
            services.AddSingleton<IUserTenantAuthorization>(new AuditOnlyAuthorization(includeUsers: true));
        }));
        using var usersOnlyClient = CreateClient(usersOnlyFactory);
        using var usersOnlyResponse = await GetTenant(usersOnlyClient, "/v1/audit-records?sort=recent", "Bearer", token, organization.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, usersOnlyResponse.StatusCode);
        var usersOnly = (await usersOnlyResponse.Content.ReadFromJsonAsync<PageResponse<AuditRecordResponse>>())!.Items;
        var usersOnlyMembership = Assert.Single(usersOnly, x => x.Action == "membership.created");
        Assert.Equal(email, usersOnlyMembership.ActorEmail);
        Assert.Null(usersOnlyMembership.AffectedEmail);
    }

    private sealed class AuditOnlyAuthorization(bool includeUsers = false) : IUserTenantAuthorization
    {
        public Task<TenantAccessDecision> CheckAccessAsync(string issuer, string subject, Guid organizationId, string? permission,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new TenantAccessDecision(permission == PermissionCodes.Tenant.AuditRead ||
                (includeUsers && permission == PermissionCodes.Tenant.UserRead)
                ? TenantAuthorizationDecision.Granted : TenantAuthorizationDecision.Forbidden, false));
    }

    /// <summary>Verifies membership mutations enforce tenant scope, permissions, and optimistic concurrency.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task MembershipMutationsRequireTenantPermissionAndVersionAndCannotCrossTenants()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var targetToken = Token(key, Guid.NewGuid().ToString("N"));
        var outsiderToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "membership-owner", "Owner org");
        using var targetResponse = await Send(client, targetToken, "membership-target", "Target org");
        using var outsiderResponse = await Send(client, outsiderToken, "membership-outsider", "Other org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var target = (await targetResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var outsider = (await outsiderResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var membershipId = Guid.NewGuid();
        await using var db = CreateContext();
        db.Memberships.Add(new Membership { Id = membershipId, OrganizationId = owner.OrganizationId, UserId = target.UserId, RoleCode = RoleCodes.Member, IsActive = true });
        await db.SaveChangesAsync();
        using var users = await GetTenant(client, "/v1/users?pageSize=1", "Bearer", ownerToken, owner.OrganizationId);
        var usersPage = (await users.Content.ReadFromJsonAsync<PageResponse<TenantUserResponse>>())!;
        Assert.Single(usersPage.Items);
        Assert.NotNull(usersPage.NextCursor);
        using var nextUsers = await GetTenant(client, $"/v1/users?pageSize=1&cursor={usersPage.NextCursor}", "Bearer", ownerToken, owner.OrganizationId);
        var nextUsersPage = (await nextUsers.Content.ReadFromJsonAsync<PageResponse<TenantUserResponse>>())!;
        Assert.Equal(new[] { owner.UserId, target.UserId }.Order(), new[] { usersPage.Items[0].Id, Assert.Single(nextUsersPage.Items).Id }.Order());
        using var outsiderUser = await GetTenant(client, $"/v1/users/{outsider.UserId:D}", "Bearer", ownerToken, owner.OrganizationId);
        using var memberships = await GetTenant(client, "/v1/memberships", "Bearer", ownerToken, owner.OrganizationId);
        using var audit = await GetTenant(client, "/v1/audit-records", "Bearer", ownerToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.NotFound, outsiderUser.StatusCode);
        Assert.Equal(2, (await memberships.Content.ReadFromJsonAsync<PageResponse<MembershipResponse>>())!.Items.Count);
        using var filtered = await GetTenant(client, $"/v1/memberships?userId={target.UserId:D}&userId={outsider.UserId:D}", "Bearer", ownerToken, owner.OrganizationId);
        var filteredPage = (await filtered.Content.ReadFromJsonAsync<PageResponse<MembershipResponse>>())!;
        Assert.Equal(membershipId, Assert.Single(filteredPage.Items).Id);
        Assert.Null(filteredPage.NextCursor);
        using var invalidIds = await GetTenant(client, "/v1/memberships?userId=invalid", "Bearer", ownerToken, owner.OrganizationId);
        using var mixedPagination = await GetTenant(client, $"/v1/memberships?userId={target.UserId:D}&pageSize=1", "Bearer", ownerToken, owner.OrganizationId);
        var tooMany = string.Join("&", Enumerable.Repeat($"userId={target.UserId:D}", 26));
        using var oversized = await GetTenant(client, $"/v1/memberships?{tooMany}", "Bearer", ownerToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.BadRequest, invalidIds.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, mixedPagination.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
        Assert.All((await audit.Content.ReadFromJsonAsync<PageResponse<AuditRecordResponse>>())!.Items,
            record => Assert.DoesNotContain(outsider.OrganizationId.ToString(), record.TargetId));
        var path = $"/v1/memberships/{membershipId:D}";
        var body = new ChangeMembershipRoleRequest(RoleCodes.Admin);
        using var noTenant = await Mutate(client, HttpMethod.Patch, path, ownerToken, null, "\"0\"", body);
        using var nonMember = await Mutate(client, HttpMethod.Patch, path, outsiderToken, owner.OrganizationId, "\"0\"", body);
        using var insufficient = await Mutate(client, HttpMethod.Patch, path, targetToken, owner.OrganizationId, "\"0\"", body);
        using var crossTenant = await Mutate(client, HttpMethod.Patch, $"/v1/memberships/{outsider.MembershipId:D}", ownerToken, owner.OrganizationId, "\"0\"", body);
        using var noVersion = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, null, body);
        using var stale = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"9\"", body);
        Assert.Equal(HttpStatusCode.BadRequest, noTenant.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, nonMember.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, insufficient.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);
        Assert.Equal((HttpStatusCode)428, noVersion.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var changed = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"0\"", body);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("\"1\"", changed.Headers.ETag!.ToString());
        Assert.Equal("{\"version\":1}", await changed.Content.ReadAsStringAsync());
        using var removed = await Mutate(client, HttpMethod.Delete, path, ownerToken, owner.OrganizationId, "\"1\"", null);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.False(await db.Memberships.AnyAsync(x => x.Id == membershipId));
    }

    /// <summary>Verifies members cannot manage roles or remove members, and administrators require MFA.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task MembershipManagementRequiresAdministratorPermissionAndMfa()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var managerToken = Token(key, Guid.NewGuid().ToString("N"));
        var adminSubject = Guid.NewGuid().ToString("N");
        var adminToken = Token(key, adminSubject);
        var targetToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "delete-owner", "Owner org");
        using var managerResponse = await Send(client, managerToken, "delete-manager", "Manager org");
        using var adminResponse = await Send(client, adminToken, "delete-admin", "Admin org");
        using var targetResponse = await Send(client, targetToken, "delete-target", "Target org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var manager = (await managerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var admin = (await adminResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var target = (await targetResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var membershipId = Guid.NewGuid();
        await using var db = CreateContext();
        db.Memberships.AddRange(
            new Membership { Id = Guid.NewGuid(), OrganizationId = owner.OrganizationId, UserId = manager.UserId, RoleCode = RoleCodes.Member, IsActive = true },
            new Membership { Id = Guid.NewGuid(), OrganizationId = owner.OrganizationId, UserId = admin.UserId, RoleCode = RoleCodes.Admin, IsActive = true },
            new Membership { Id = membershipId, OrganizationId = owner.OrganizationId, UserId = target.UserId, RoleCode = RoleCodes.Member, IsActive = true });
        await db.SaveChangesAsync();

        var path = $"/v1/memberships/{membershipId:D}";
        using var forbiddenChange = await Mutate(client, HttpMethod.Patch, path, managerToken, owner.OrganizationId, "\"0\"", new ChangeMembershipRoleRequest(RoleCodes.Admin));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenChange.StatusCode);
        using var roleChange = await Mutate(client, HttpMethod.Patch, path, adminToken, owner.OrganizationId, "\"0\"", new ChangeMembershipRoleRequest(RoleCodes.Admin));
        Assert.Equal(HttpStatusCode.OK, roleChange.StatusCode);
        using var managerRemoval = await Mutate(client, HttpMethod.Delete, path, managerToken, owner.OrganizationId, "\"1\"", null);
        using var adminWithoutMfa = await Mutate(client, HttpMethod.Delete, path, Token(key, adminSubject, includeMfa: false), owner.OrganizationId, "\"1\"", null);
        Assert.Equal(HttpStatusCode.Forbidden, managerRemoval.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adminWithoutMfa.StatusCode);
        Assert.Contains("mfa-required", await adminWithoutMfa.Content.ReadAsStringAsync());
        Assert.True(await db.Memberships.AsNoTracking().AnyAsync(x => x.Id == membershipId));
        Assert.False(await db.AuditRecords.AsNoTracking().AnyAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.removed"));

        using var adminRemoval = await Mutate(client, HttpMethod.Delete, path, adminToken, owner.OrganizationId, "\"1\"", null);
        Assert.Equal(HttpStatusCode.NoContent, adminRemoval.StatusCode);
        Assert.False(await db.Memberships.AsNoTracking().AnyAsync(x => x.Id == membershipId));
        Assert.True(await db.Users.AsNoTracking().AnyAsync(x => x.Id == target.UserId));
        Assert.True(await db.Memberships.AsNoTracking().AnyAsync(x => x.OrganizationId == target.OrganizationId && x.UserId == target.UserId));
        Assert.Single(await db.AuditRecords.AsNoTracking().Where(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.removed").ToListAsync());
    }

    /// <summary>Verifies only an administrator can remove their own membership while preserving their identity.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RemovingLastMembershipPreservesIdentityAndRevokesTenantAccess()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var subject = Guid.NewGuid().ToString("N");
        var memberToken = Token(key, subject);
        using var ownerResponse = await Send(client, ownerToken, "last-member-owner", "Owner org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var userId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();

        await using var db = CreateContext();
        db.Users.Add(new User { Id = userId, Status = "active", Email = "member@example.invalid", NormalizedEmail = "MEMBER@EXAMPLE.INVALID" });
        db.ExternalIdentities.Add(new ExternalIdentity { Id = Guid.NewGuid(), UserId = userId, Issuer = Issuer, Subject = subject });
        db.Memberships.Add(new Membership { Id = membershipId, OrganizationId = owner.OrganizationId, UserId = userId, RoleCode = RoleCodes.Member, IsActive = true });
        await db.SaveChangesAsync();

        using var before = await GetTenant(client, $"/v1/organizations/{owner.OrganizationId:D}/member-count", "Bearer", memberToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        var path = $"/v1/memberships/{membershipId:D}";
        using var memberSelf = await Mutate(client, HttpMethod.Delete, path, memberToken, owner.OrganizationId, "\"0\"", null);
        using var memberSelfEndpoint = await Mutate(client, HttpMethod.Delete, $"{path}/self", memberToken, owner.OrganizationId, "\"0\"", null);
        Assert.Equal(HttpStatusCode.Forbidden, memberSelf.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, memberSelfEndpoint.StatusCode);
        using var ownerLeave = await Mutate(client, HttpMethod.Delete, $"/v1/memberships/{owner.MembershipId:D}", ownerToken,
            owner.OrganizationId, "\"0\"", null);
        using var ownerSelfEndpoint = await Mutate(client, HttpMethod.Delete, $"/v1/memberships/{owner.MembershipId:D}/self", ownerToken,
            owner.OrganizationId, "\"0\"", null);
        Assert.Equal(HttpStatusCode.Conflict, ownerLeave.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, ownerSelfEndpoint.StatusCode);

        var membership = await db.Memberships.SingleAsync(x => x.Id == membershipId);
        membership.RoleCode = RoleCodes.Admin;
        await db.SaveChangesAsync();
        await db.Entry(membership).ReloadAsync();
        var version = $"\"{membership.Version}\"";
        using var otherMembership = await Mutate(client, HttpMethod.Delete, $"/v1/memberships/{owner.MembershipId:D}/self", memberToken,
            owner.OrganizationId, "\"0\"", null);
        Assert.Equal(HttpStatusCode.NotFound, otherMembership.StatusCode);
        using var staleLeave = await Mutate(client, HttpMethod.Delete, path, memberToken, owner.OrganizationId, "\"999\"", null);
        using var staleSelfEndpoint = await Mutate(client, HttpMethod.Delete, $"{path}/self", memberToken, owner.OrganizationId, "\"999\"", null);
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleLeave.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleSelfEndpoint.StatusCode);
        using var noMfa = await Mutate(client, HttpMethod.Delete, path, Token(key, subject, includeMfa: false),
            owner.OrganizationId, version, null);
        Assert.Equal(HttpStatusCode.Forbidden, noMfa.StatusCode);
        using var removed = await Mutate(client, HttpMethod.Delete, path, memberToken, owner.OrganizationId, version, null);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        using var after = await GetTenant(client, $"/v1/organizations/{owner.OrganizationId:D}/member-count", "Bearer", memberToken, owner.OrganizationId);
        using var profile = await Get(client, "/v1/me", memberToken);
        using var organizations = await Get(client, "/v1/me/organizations", memberToken);
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        Assert.Equal(HttpStatusCode.OK, organizations.StatusCode);
        Assert.Empty((await organizations.Content.ReadFromJsonAsync<CurrentUserOrganizationsResponse>())!.Items);
        Assert.True(await db.Users.AsNoTracking().AnyAsync(x => x.Id == userId));
        Assert.True(await db.ExternalIdentities.AsNoTracking().AnyAsync(x => x.UserId == userId && x.Subject == subject));
        Assert.False(await db.Memberships.AsNoTracking().AnyAsync(x => x.UserId == userId));
        Assert.Single(await db.AuditRecords.AsNoTracking().Where(x => x.OrganizationId == owner.OrganizationId && x.Action == "membership.removed").ToListAsync());

        using var create = await Mutate(client, HttpMethod.Post, "/v1/organizations", memberToken, null, null,
            new Identity.Contracts.V1.Organizations.CreateOrganizationRequest("New organization"), "last-member-new-organization");
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
    }

}
