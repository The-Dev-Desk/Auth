using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Identity.Application.Identity;
using Identity.Contracts.V1.Users;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using CreateOrganizationResponse = Identity.Contracts.V1.Onboarding.CreateOrganizationResponse;

namespace Identity.IntegrationTests.Features.Users;

/// <summary>Verifies current-user discovery and tenant-scoped user HTTP updates.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class UserHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Requires a separate management client before enabling display-name writes.</summary>
    [Fact]
    public void DisplayNameCannotReuseProfileReadClient()
    {
        using var key = RSA.Create(2048);
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider());
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Iam:DisplayNameEnabled", "true");
            builder.UseSetting("Iam:DisplayNameAuth0ClientId", "test-client");
            builder.UseSetting("Iam:DisplayNameAuth0ClientSecret", "test-secret");
        });
        var error = Assert.Throws<InvalidOperationException>(() => CreateClient(factory));
        Assert.Contains("separate Auth0 client", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Limits display-name operations to the authenticated active local account and validates updates.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DisplayNameIsSelfScopedAndProviderErrorsAreExplicit()
    {
        using var key = RSA.Create(2048);
        var provider = new FakeDisplayNames();
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider());
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Iam:DisplayNameEnabled", "true");
            builder.UseSetting("Iam:DisplayNameAuth0ClientId", "display-name-client");
            builder.UseSetting("Iam:DisplayNameAuth0ClientSecret", "test-secret");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDisplayNameProvider>();
                services.AddSingleton<IDisplayNameProvider>(provider);
            });
        });
        using var client = CreateClient(factory);
        var subject = Guid.NewGuid().ToString("N");
        var token = Token(key, subject, includeMfa: false);
        using var anonymous = await client.GetAsync("/v1/me/display-name");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var missing = await Get(client, "/v1/me/display-name", token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Empty(provider.Names);
        using var registration = await Mutate(client, HttpMethod.Post, "/v1/me/registration", token, null, null, null);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        using var initial = await Get(client, "/v1/me/display-name", token);
        Assert.Null((await initial.Content.ReadFromJsonAsync<DisplayNameResponse>())!.DisplayName);
        using var invalid = await Mutate(client, HttpMethod.Put, "/v1/me/display-name", token, null, null, new { displayName = "  " });
        using var tooLong = await Mutate(client, HttpMethod.Put, "/v1/me/display-name", token, null, null, new { displayName = new string('a', 101) });
        using var control = await Mutate(client, HttpMethod.Put, "/v1/me/display-name", token, null, null, new { displayName = "A\nB" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, control.StatusCode);
        Assert.Empty(provider.Names);
        using var saved = await Mutate(client, HttpMethod.Put, "/v1/me/display-name", token, null, null, new { displayName = "  Display name  ", subject = "other" });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("no-store", saved.Headers.CacheControl!.ToString());
        Assert.Equal("Display name", (await saved.Content.ReadFromJsonAsync<DisplayNameResponse>())!.DisplayName);
        Assert.Equal("Display name", provider.Names[subject]);
        provider.Fail = true;
        using var unavailable = await Get(client, "/v1/me/display-name", token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Contains("identity-provider-unavailable", await unavailable.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>Verifies standalone account registration is verified and idempotent under concurrency.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task StandaloneRegistrationRequiresVerificationAndCreatesOneAccount()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider { Verified = false };
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var subject = Guid.NewGuid().ToString("N");
        var token = Token(key, subject, includeMfa: false);

        using var unverified = await Mutate(client, HttpMethod.Post, "/v1/me/registration", token, null, null, null);
        Assert.Equal(HttpStatusCode.Forbidden, unverified.StatusCode);
        using var missing = await Get(client, "/v1/me", token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        identity.Verified = true;
        var responses = await Task.WhenAll(Enumerable.Range(0, 3)
            .Select(_ => Mutate(client, HttpMethod.Post, "/v1/me/registration", token, null, null, null)));
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
            var users = await Task.WhenAll(responses.Select(response => response.Content.ReadFromJsonAsync<CurrentUserResponse>()));
            var user = Assert.IsType<CurrentUserResponse>(users[0]);
            Assert.All(users, result => Assert.Equal(user, result));
            Assert.False(user.OwnsOrganization);

            using var organizations = await Get(client, "/v1/me/organizations", token);
            Assert.Empty((await organizations.Content.ReadFromJsonAsync<CurrentUserOrganizationsResponse>())!.Items);
            await using var db = CreateContext();
            Assert.Equal(1, await db.ExternalIdentities.CountAsync(x => x.Issuer == Issuer && x.Subject == subject));
            Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.Action == "user.created" && x.TargetId == user.Id.ToString()));
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }
    }

    /// <summary>Verifies registration does not link a different identity by email.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task StandaloneRegistrationRejectsAnotherIdentityWithTheSameEmail()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider { Email = $"{Guid.NewGuid():N}@example.invalid" };
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        using var first = await Mutate(client, HttpMethod.Post, "/v1/me/registration",
            Token(key, Guid.NewGuid().ToString("N")), null, null, null);
        using var second = await Mutate(client, HttpMethod.Post, "/v1/me/registration",
            Token(key, Guid.NewGuid().ToString("N")), null, null, null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    /// <summary>Verifies standalone registration preserves an unfinished onboarding attempt.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task StandaloneRegistrationDoesNotInvalidatePendingOnboarding()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var attempt = await Mutate(client, HttpMethod.Post, "/v1/organization-creation-attempt", token,
            null, null, new { organizationName = "Pending organization" });
        Assert.Equal(HttpStatusCode.OK, attempt.StatusCode);
        using var registration = await Mutate(client, HttpMethod.Post, "/v1/me/registration", token, null, null, null);
        Assert.Equal(HttpStatusCode.Conflict, registration.StatusCode);
        Assert.Contains("organization-attempt-pending", await registration.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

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
            RoleCode = RoleCodes.Member,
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
        Assert.Equal(new CurrentUserOrganization(other.OrganizationId, "Second", otherMembership.Id, RoleCodes.Member), organizations[other.OrganizationId]);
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
            RoleCode = RoleCodes.Member,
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

    private sealed class FakeDisplayNames : IDisplayNameProvider
    {
        /// <summary>Gets display names indexed by provider subject.</summary>
        public Dictionary<string, string> Names { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets or sets whether provider calls fail.</summary>
        public bool Fail { get; set; }

        /// <inheritdoc />
        public Task<string?> GetDisplayNameAsync(string issuer, string subject, CancellationToken cancellationToken)
        {
            if (Fail) throw new IdentityProviderUnavailableException("Test provider unavailable.");
            return Task.FromResult(Names.GetValueOrDefault(subject));
        }

        /// <inheritdoc />
        public Task SetDisplayNameAsync(string issuer, string subject, string displayName, CancellationToken cancellationToken)
        {
            if (Fail) throw new IdentityProviderUnavailableException("Test provider unavailable.");
            Names[subject] = displayName;
            return Task.CompletedTask;
        }
    }

}
