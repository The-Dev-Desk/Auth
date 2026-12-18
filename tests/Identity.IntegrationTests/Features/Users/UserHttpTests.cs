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
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CurrentUserAndOrganizationDiscoveryAreScopedPaginatedAndRespectLiveStatus()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var subject = Guid.NewGuid().ToString("N");
        var token = Token(key, subject);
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
        Assert.Equal(new CurrentUserResponse(created.UserId, FakeIdentityProvider.EmailFor(subject), true),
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
        using var selected = await Get(client, $"/v1/me/organizations/{other.OrganizationId:D}", token);
        Assert.Equal(organizations[other.OrganizationId], await selected.Content.ReadFromJsonAsync<CurrentUserOrganization>());
        using var inaccessible = await Get(client, $"/v1/me/organizations/{created.OrganizationId:D}", otherToken);
        Assert.Equal(HttpStatusCode.NotFound, inaccessible.StatusCode);
        using var sortedFirst = await Get(client, "/v1/me/organizations?sort=name&pageSize=1&search=", token);
        var sortedPage = (await sortedFirst.Content.ReadFromJsonAsync<CurrentUserOrganizationsResponse>())!;
        Assert.Equal("First", Assert.Single(sortedPage.Items).Name);
        Assert.NotNull(sortedPage.NextCursor);
        using var sortedNext = await Get(client, $"/v1/me/organizations?sort=name&pageSize=1&search=&cursor={sortedPage.NextCursor}", token);
        Assert.Equal("Second", Assert.Single((await sortedNext.Content.ReadFromJsonAsync<CurrentUserOrganizationsResponse>())!.Items).Name);
        using var mismatchedSearch = await Get(client, $"/v1/me/organizations?sort=name&search=First&cursor={sortedPage.NextCursor}", token);
        Assert.Equal(HttpStatusCode.BadRequest, mismatchedSearch.StatusCode);
        using var searchId = await Get(client, $"/v1/me/organizations?sort=name&search={other.OrganizationId:D}", token);
        Assert.Equal(other.OrganizationId, Assert.Single((await searchId.Content.ReadFromJsonAsync<CurrentUserOrganizationsResponse>())!.Items).Id);
        using var searchUsers = await GetTenant(client, $"/v1/users?sort=email&search={FakeIdentityProvider.EmailFor(subject)[..8]}", "Bearer", token, created.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, searchUsers.StatusCode);
        Assert.Contains(FakeIdentityProvider.EmailFor(subject), await searchUsers.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        using var invalidSortedCursor = await GetTenant(client, "/v1/users?sort=email&cursor=invalid", "Bearer", token, created.OrganizationId);
        Assert.Equal(HttpStatusCode.BadRequest, invalidSortedCursor.StatusCode);
        using var invalidCursor = await Get(client, "/v1/me/organizations?cursor=invalid", token);
        using var invalidSize = await Get(client, "/v1/me/organizations?pageSize=101", token);
        Assert.Equal(HttpStatusCode.BadRequest, invalidCursor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidSize.StatusCode);

        await db.Organizations.Where(x => x.Id == created.OrganizationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        using var memberOnly = await Get(client, "/v1/me", token);
        Assert.False((await memberOnly.Content.ReadFromJsonAsync<CurrentUserResponse>())!.OwnsOrganization);
        await db.Organizations.Where(x => x.Id == created.OrganizationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "archived"));
        using var archivedOwner = await Get(client, "/v1/me", token);
        Assert.True((await archivedOwner.Content.ReadFromJsonAsync<CurrentUserResponse>())!.OwnsOrganization);
        await db.Organizations.Where(x => x.Id == created.OrganizationId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "active"));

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

    /// <summary>Verifies global profile changes invalidate the tenant-user ETag without changing the membership version.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task TenantUserETagTracksGlobalProfileChanges()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var targetToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "etag-owner", "Owner");
        using var targetResponse = await Send(client, targetToken, "etag-target", "Target");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var target = (await targetResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        await using var db = CreateContext();
        db.Memberships.Add(new Membership
        {
            Id = Guid.NewGuid(),
            OrganizationId = owner.OrganizationId,
            UserId = target.UserId,
            RoleCode = RoleCodes.User,
            IsActive = true
        });
        await db.SaveChangesAsync();

        var path = $"/v1/users/{target.UserId:D}";
        using var before = await GetTenant(client, path, "Bearer", ownerToken, owner.OrganizationId);
        var originalTag = before.Headers.ETag!.ToString();
        Assert.DoesNotContain("displayName", await before.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        await db.Users.Where(x => x.Id == target.UserId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Email, "changed@example.invalid"));
        using var changedEmail = await GetTenant(client, path, "Bearer", ownerToken, owner.OrganizationId);
        var emailTag = changedEmail.Headers.ETag!.ToString();
        Assert.NotEqual(originalTag, emailTag);
        Assert.Equal("changed@example.invalid", (await changedEmail.Content.ReadFromJsonAsync<TenantUserResponse>())!.Email);
        await db.Users.Where(x => x.Id == target.UserId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        using var changedStatus = await GetTenant(client, path, "Bearer", ownerToken, owner.OrganizationId);
        Assert.NotEqual(emailTag, changedStatus.Headers.ETag!.ToString());
        Assert.Equal("disabled", (await changedStatus.Content.ReadFromJsonAsync<TenantUserResponse>())!.Status);
    }

}
