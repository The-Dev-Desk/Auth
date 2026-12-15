using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Identity.Contracts.V1.Users;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CreateOrganizationResponse = Identity.Contracts.V1.Onboarding.CreateOrganizationResponse;

namespace Identity.IntegrationTests.Features.Users;

/// <summary>Verifies current-user discovery and tenant-scoped user HTTP updates.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class UserHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Verifies user and organization discovery enforce identity scope, pagination, and current status.</summary>
    [Fact]
    public async Task CurrentUserAndOrganizationDiscoveryAreScopedPaginatedAndRespectLiveStatus()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        var otherToken = Token(key, Guid.NewGuid().ToString("N"));
        using var missing = await Get(client, "/v1/me", token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var createdResponse = await Send(client, token, "current-user", "First");
        using var otherResponse = await Send(client, otherToken, "other-user", "Second");
        var created = (await createdResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var other = (await otherResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        await using var db = CreateContext();
        db.Memberships.Add(new Membership
        {
            Id = Guid.NewGuid(),
            OrganizationId = other.OrganizationId,
            UserId = created.UserId,
            RoleCode = RoleCodes.User,
            IsActive = true
        });
        await db.SaveChangesAsync();

        using var me = await Get(client, "/v1/me", token);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal("no-store", me.Headers.CacheControl!.ToString());
        Assert.Equal(new CurrentUserResponse(created.UserId, "Provider Name", "verified@example.invalid"),
            await me.Content.ReadFromJsonAsync<CurrentUserResponse>());
        using var first = await Get(client, "/v1/me/organizations?pageSize=1", token);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var page = (await first.Content.ReadFromJsonAsync<CurrentUserOrganizationsResponse>())!;
        Assert.Single(page.Items);
        Assert.NotNull(page.NextCursor);
        using var second = await Get(client, $"/v1/me/organizations?pageSize=1&cursor={page.NextCursor}", token);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var next = (await second.Content.ReadFromJsonAsync<CurrentUserOrganizationsResponse>())!;
        Assert.Single(next.Items);
        Assert.Null(next.NextCursor);
        Assert.Equal(new[] { created.OrganizationId, other.OrganizationId }.Order(), new[] { page.Items[0].Id, next.Items[0].Id }.Order());
        var organizations = page.Items.Concat(next.Items).ToDictionary(item => item.Id);
        Assert.Equal(new CurrentUserOrganization(created.OrganizationId, "First", created.MembershipId, RoleCodes.Owner), organizations[created.OrganizationId]);
        var otherMembership = await db.Memberships.AsNoTracking().SingleAsync(x => x.OrganizationId == other.OrganizationId && x.UserId == created.UserId);
        Assert.Equal(new CurrentUserOrganization(other.OrganizationId, "Second", otherMembership.Id, RoleCodes.User), organizations[other.OrganizationId]);
        using var invalidCursor = await Get(client, "/v1/me/organizations?cursor=invalid", token);
        using var invalidSize = await Get(client, "/v1/me/organizations?pageSize=101", token);
        Assert.Equal(HttpStatusCode.BadRequest, invalidCursor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidSize.StatusCode);

        await db.Organizations.Where(x => x.Id == other.OrganizationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        using var activeOnly = await Get(client, "/v1/me/organizations", token);
        var active = (await activeOnly.Content.ReadFromJsonAsync<CurrentUserOrganizationsResponse>())!;
        Assert.Equal(created.OrganizationId, Assert.Single(active.Items).Id);
        await db.Users.Where(x => x.Id == created.UserId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        using var disabledUser = await Get(client, "/v1/me", token);
        using var disabledOrganizations = await Get(client, "/v1/me/organizations", token);
        Assert.Equal(HttpStatusCode.Unauthorized, disabledUser.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, disabledOrganizations.StatusCode);
    }

    /// <summary>Verifies tenant display-name updates are isolated, versioned, and committed atomically with audit.</summary>
    [Fact]
    public async Task TenantUserProfileUpdatesAreScopedVersionedAndAtomic()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var readerToken = Token(key, Guid.NewGuid().ToString("N"));
        using var onboarded = await Send(client, ownerToken, "profile-owner", "Initial");
        using var readerResponse = await Send(client, readerToken, "profile-reader", "Reader");
        var owner = (await onboarded.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var reader = (await readerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        using var otherOrgResponse = await Mutate(client, HttpMethod.Post, "/v1/organizations", ownerToken, null, null,
            new Identity.Contracts.V1.Organizations.CreateOrganizationRequest("Second"), "profile-second");
        var otherOrg = (await otherOrgResponse.Content.ReadFromJsonAsync<Identity.Contracts.V1.Organizations.CreateOrganizationResponse>())!;
        await using var db = CreateContext();
        db.Memberships.Add(new Membership
        {
            Id = Guid.NewGuid(),
            OrganizationId = owner.OrganizationId,
            UserId = reader.UserId,
            RoleCode = RoleCodes.ReadOnly,
            IsActive = true
        });
        await db.SaveChangesAsync();
        var path = $"/v1/users/{owner.UserId:D}";
        using var before = await GetTenant(client, path, "Bearer", ownerToken, owner.OrganizationId);
        Assert.Equal("\"0\"", before.Headers.ETag!.ToString());
        using var missingVersion = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, null, new UpdateTenantUserRequest("New"));
        Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
        using var forbidden = await Mutate(client, HttpMethod.Patch, path, readerToken, owner.OrganizationId, "\"0\"", new UpdateTenantUserRequest("New"));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var updated = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"0\"", new UpdateTenantUserRequest("  Tenant Name  "));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("\"1\"", updated.Headers.ETag!.ToString());
        Assert.Equal("Tenant Name", (await updated.Content.ReadFromJsonAsync<TenantUserResponse>())!.DisplayName);
        using var otherTenant = await GetTenant(client, path, "Bearer", ownerToken, otherOrg.OrganizationId);
        Assert.Equal("Provider Name", (await otherTenant.Content.ReadFromJsonAsync<TenantUserResponse>())!.DisplayName);
        Assert.Equal("Provider Name", (await db.Users.AsNoTracking().SingleAsync(x => x.Id == owner.UserId)).DisplayName);
        using var stale = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"0\"", new UpdateTenantUserRequest("Other"));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var unchanged = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"1\"", new UpdateTenantUserRequest("Tenant Name"));
        Assert.Equal("\"1\"", unchanged.Headers.ETag!.ToString());
        var concurrent = await Task.WhenAll(
            Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"1\"", new UpdateTenantUserRequest("First")),
            Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"1\"", new UpdateTenantUserRequest("Second")));
        using var one = concurrent[0];
        using var two = concurrent[1];
        Assert.Contains(concurrent, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Contains(concurrent, x => x.StatusCode == HttpStatusCode.PreconditionFailed);
        Assert.Equal(2, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "user.updated"));
        await using var connection = new SqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_user_update CHECK (Action <> 'user.updated')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            using var failed = await Mutate(client, HttpMethod.Patch, path, ownerToken, owner.OrganizationId, "\"2\"", new UpdateTenantUserRequest("Rollback"));
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            var membership = await db.Memberships.AsNoTracking().SingleAsync(x => x.Id == owner.MembershipId);
            Assert.NotEqual("Rollback", membership.TenantDisplayName);
            Assert.Equal(2, membership.Version);
            Assert.Equal(2, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "user.updated"));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_user_update", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

}
