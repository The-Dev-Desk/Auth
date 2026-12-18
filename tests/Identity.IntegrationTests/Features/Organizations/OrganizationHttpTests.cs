using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Identity.Contracts.V1.Organizations;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CreateOrganizationResponse = Identity.Contracts.V1.Onboarding.CreateOrganizationResponse;

namespace Identity.IntegrationTests.Features.Organizations;

/// <summary>Verifies organization HTTP creation, updates, archiving, and ownership transfers.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class OrganizationHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Verifies ownership transfer requires the selected tenant and current owner and returns the updated version.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task OwnershipTransferRequiresMatchingTenantAndOwnerAndReturnsNewVersion()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var targetToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "transfer-owner", "Owner org");
        using var targetResponse = await Send(client, targetToken, "transfer-target", "Target org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var target = (await targetResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        await using var db = CreateContext();
        db.Memberships.Add(new Membership { Id = Guid.NewGuid(), OrganizationId = owner.OrganizationId, UserId = target.UserId, RoleCode = RoleCodes.Member, IsActive = true });
        await db.SaveChangesAsync();
        var path = $"/v1/organizations/{owner.OrganizationId:D}/ownership-transfers";
        var body = new TransferOwnershipRequest(target.UserId, "approved");
        using var mismatched = await Mutate(client, HttpMethod.Post, path, ownerToken, target.OrganizationId, "\"0\"", body);
        using var stale = await Mutate(client, HttpMethod.Post, path, ownerToken, owner.OrganizationId, "\"2\"", body);
        Assert.Equal(HttpStatusCode.NotFound, mismatched.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var transferred = await Mutate(client, HttpMethod.Post, path, ownerToken, owner.OrganizationId, "\"0\"", body);
        Assert.Equal(HttpStatusCode.OK, transferred.StatusCode);
        Assert.Equal("\"1\"", transferred.Headers.ETag!.ToString());
        Assert.Equal(target.UserId, (await db.Organizations.SingleAsync(x => x.Id == owner.OrganizationId)).OwnerUserId);
        using var previousOwner = await Mutate(client, HttpMethod.Post, path, ownerToken, owner.OrganizationId, "\"1\"", body);
        Assert.Equal(HttpStatusCode.Forbidden, previousOwner.StatusCode);
    }

    /// <summary>Verifies registered active users can create additional organizations with idempotent retries.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RegisteredUsersCanCreateAdditionalOrganizationsIdempotently()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        var request = new Identity.Contracts.V1.Organizations.CreateOrganizationRequest("New org");
        using var unregistered = await Mutate(client, HttpMethod.Post, "/v1/organizations", token, null, null, request, "new-organization");
        Assert.Equal(HttpStatusCode.NotFound, unregistered.StatusCode);
        using var onboarded = await Send(client, token, "initial-organization", "Initial");
        var user = (await onboarded.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var results = await Task.WhenAll(
            Mutate(client, HttpMethod.Post, "/v1/organizations", token, null, null, request, "new-organization"),
            Mutate(client, HttpMethod.Post, "/v1/organizations", token, null, null, request, "new-organization"));
        using var first = results[0];
        using var second = results[1];
        Assert.Contains(results, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Contains(results, x => x.StatusCode == HttpStatusCode.OK);
        var created = (await first.Content.ReadFromJsonAsync<Identity.Contracts.V1.Organizations.CreateOrganizationResponse>())!;
        var replay = (await second.Content.ReadFromJsonAsync<Identity.Contracts.V1.Organizations.CreateOrganizationResponse>())!;
        Assert.Equal(created, replay);
        Assert.NotEqual(Guid.Empty, created.OrganizationId);
        Assert.NotEqual(Guid.Empty, created.MembershipId);
        Assert.Equal(0, created.Version);
        Assert.All(results, result => Assert.Equal("\"0\"", result.Headers.ETag!.ToString()));
        using var conflict = await Mutate(client, HttpMethod.Post, "/v1/organizations", token, null, null,
            new Identity.Contracts.V1.Organizations.CreateOrganizationRequest("Different"), "new-organization");
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        await using var db = CreateContext();
        var organization = await db.Organizations.SingleAsync(x => x.Id == created.OrganizationId);
        Assert.Equal(user.UserId, organization.OwnerUserId);
        Assert.Equal(RoleCodes.Owner, (await db.Memberships.SingleAsync(x => x.Id == created.MembershipId)).RoleCode);
        Assert.Equal(2, await db.AuditRecords.CountAsync(x => x.OrganizationId == created.OrganizationId));
        await db.Users.Where(x => x.Id == user.UserId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        using var disabled = await Mutate(client, HttpMethod.Post, "/v1/organizations", token, null, null, request, "another-organization");
        Assert.Equal(HttpStatusCode.Unauthorized, disabled.StatusCode);
    }

    /// <summary>Verifies versioned organization updates and archiving block tenant access while retaining memberships.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task OrganizationUpdatesAreVersionedAndArchivingBlocksTenantAccessWithoutDeletingMemberships()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var onboarded = await Send(client, token, "archive-owner", "Initial");
        var created = (await onboarded.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var path = $"/v1/organizations/{created.OrganizationId:D}";
        using var stale = await Mutate(client, HttpMethod.Patch, path, token, created.OrganizationId, "\"5\"", new UpdateOrganizationRequest("New name"));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var renamed = await Mutate(client, HttpMethod.Patch, path, token, created.OrganizationId, "\"0\"", new UpdateOrganizationRequest("New name"));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal("\"1\"", renamed.Headers.ETag!.ToString());
        Assert.Equal("{\"version\":1}", await renamed.Content.ReadAsStringAsync());
        using var unchanged = await Mutate(client, HttpMethod.Patch, path, token, created.OrganizationId, "\"1\"", new UpdateOrganizationRequest("New name"));
        Assert.Equal("\"1\"", unchanged.Headers.ETag!.ToString());
        using var archived = await Mutate(client, HttpMethod.Post, $"{path}/archive", token, created.OrganizationId, "\"1\"", null);
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        Assert.Equal("\"2\"", archived.Headers.ETag!.ToString());
        Assert.Equal("{\"version\":2}", await archived.Content.ReadAsStringAsync());
        using var inaccessible = await GetTenant(client, path, "Bearer", token, created.OrganizationId);
        Assert.Equal(HttpStatusCode.NotFound, inaccessible.StatusCode);
        await using var db = CreateContext();
        var organization = await db.Organizations.SingleAsync(x => x.Id == created.OrganizationId);
        Assert.Equal("archived", organization.Status);
        Assert.InRange(organization.ArchivedAt!.Value, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(created.UserId, organization.OwnerUserId);
        Assert.True(await db.Memberships.AnyAsync(x => x.Id == created.MembershipId));
        Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.OrganizationId == created.OrganizationId && x.Action == "organization.archived"));
    }

    /// <summary>Verifies owner-only closure and recovery preserve memberships and enforce authentication, MFA, versions, and audit atomicity.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task OnlyOwnerCanArchiveAndRecoverOrganization()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var ownerSubject = Guid.NewGuid().ToString("N");
        var ownerToken = Token(key, ownerSubject);
        var adminToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "recovery-owner", "Recovery org");
        using var adminResponse = await Send(client, adminToken, "recovery-admin", "Admin org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var admin = (await adminResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        await using var db = CreateContext();
        db.Memberships.Add(new Membership { Id = Guid.NewGuid(), OrganizationId = owner.OrganizationId, UserId = admin.UserId, RoleCode = RoleCodes.Admin, IsActive = true });
        await db.SaveChangesAsync();
        var path = $"/v1/organizations/{owner.OrganizationId:D}";
        using var denied = await Mutate(client, HttpMethod.Post, $"{path}/archive", adminToken, owner.OrganizationId, "\"0\"", null);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var rename = await Mutate(client, HttpMethod.Patch, path, adminToken, owner.OrganizationId, "\"0\"", new UpdateOrganizationRequest("Renamed"));
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        using var archive = await Mutate(client, HttpMethod.Post, $"{path}/archive", ownerToken, owner.OrganizationId, "\"1\"", null);
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        var archiveTime = (await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == owner.OrganizationId)).ArchivedAt;
        Assert.NotNull(archiveTime);
        using var ownerList = await Get(client, "/v1/me/archived-organizations", ownerToken);
        var owned = (await ownerList.Content.ReadFromJsonAsync<ArchivedOrganizationsResponse>())!;
        Assert.Contains(owned.Items, x => x.Id == owner.OrganizationId && x.Version == 2);
        using var adminList = await Get(client, "/v1/me/archived-organizations", adminToken);
        Assert.DoesNotContain((await adminList.Content.ReadFromJsonAsync<ArchivedOrganizationsResponse>())!.Items, x => x.Id == owner.OrganizationId);
        using var forbidden = await Mutate(client, HttpMethod.Post, $"{path}/restore", adminToken, null, "\"2\"", null);
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        using var noMfa = await Mutate(client, HttpMethod.Post, $"{path}/restore", Token(key, ownerSubject, includeMfa: false), null, "\"2\"", null);
        Assert.Equal(HttpStatusCode.Forbidden, noMfa.StatusCode);
        using var stale = await Mutate(client, HttpMethod.Post, $"{path}/restore", ownerToken, null, "\"1\"", null);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);

        await using var connection = new SqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_organization_restore CHECK (Action <> 'organization.restored')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            using var failed = await Mutate(client, HttpMethod.Post, $"{path}/restore", ownerToken, null, "\"2\"", null);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal("archived", (await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == owner.OrganizationId)).Status);
            Assert.Equal(archiveTime, (await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == owner.OrganizationId)).ArchivedAt);
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_organization_restore", connection);
            await cleanup.ExecuteNonQueryAsync();
        }

        var results = await Task.WhenAll(
            Mutate(client, HttpMethod.Post, $"{path}/restore", ownerToken, null, "\"2\"", null),
            Mutate(client, HttpMethod.Post, $"{path}/restore", ownerToken, null, "\"2\"", null));
        using var first = results[0];
        using var second = results[1];
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.NotFound);
        Assert.Equal("\"3\"", results.Single(x => x.StatusCode == HttpStatusCode.OK).Headers.ETag!.ToString());
        Assert.Equal(2, await db.Memberships.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.IsActive));
        Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.OrganizationId == owner.OrganizationId && x.Action == "organization.restored"));
        Assert.Null((await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == owner.OrganizationId)).ArchivedAt);
        using var accessible = await GetTenant(client, path, "Bearer", adminToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, accessible.StatusCode);
    }

    /// <summary>Verifies concurrent updates fence stale versions and audit failures roll back organization changes.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentOrganizationUpdatesFenceStaleVersionAndAuditFailureRollsBack()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var onboarded = await Send(client, token, "update-owner", "Initial");
        var created = (await onboarded.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var path = $"/v1/organizations/{created.OrganizationId:D}";
        var results = await Task.WhenAll(
            Mutate(client, HttpMethod.Patch, path, token, created.OrganizationId, "\"0\"", new UpdateOrganizationRequest("First")),
            Mutate(client, HttpMethod.Patch, path, token, created.OrganizationId, "\"0\"", new UpdateOrganizationRequest("Second")));
        using var first = results[0];
        using var second = results[1];
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.PreconditionFailed);
        await using var db = CreateContext();
        var before = await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == created.OrganizationId);
        Assert.Equal(1, before.Version);
        await using var connection = new SqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using (var setup = new SqlCommand("ALTER TABLE AuditRecords WITH NOCHECK ADD CONSTRAINT test_reject_organization_update CHECK (Action <> 'organization.updated')", connection))
            await setup.ExecuteNonQueryAsync();
        try
        {
            using var failed = await Mutate(client, HttpMethod.Patch, path, token, created.OrganizationId, "\"1\"", new UpdateOrganizationRequest("Should roll back"));
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            var after = await db.Organizations.AsNoTracking().SingleAsync(x => x.Id == created.OrganizationId);
            Assert.Equal(before.Name, after.Name);
            Assert.Equal(before.Version, after.Version);
            Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.OrganizationId == created.OrganizationId && x.Action == "organization.updated"));
        }
        finally
        {
            await using var cleanup = new SqlCommand("ALTER TABLE AuditRecords DROP CONSTRAINT test_reject_organization_update", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

}
