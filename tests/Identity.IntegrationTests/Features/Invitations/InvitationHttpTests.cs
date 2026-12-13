using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Identity.Application.Features.Invitations.Delivery;
using Identity.Contracts.V1.Catalog;
using Identity.Contracts.V1.Invitations;
using Identity.Contracts.V1.Pagination;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Invitations.Delivery;
using Identity.Infrastructure.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CreateOrganizationResponse = Identity.Contracts.V1.Onboarding.CreateOrganizationResponse;

namespace Identity.IntegrationTests.Features.Invitations;

/// <summary>Verifies invitation HTTP workflows and their authorization boundaries.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class InvitationHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Verifies tenant isolation, delivery, acceptance, replay, and non-disclosure of invitation tokens.</summary>
    [Fact]
    public async Task InvitationHttpFlowIsTenantScopedAndDeliveredWithoutReturningToken()
    {
        using var key = RSA.Create(2048);
        var keys = new FakeInvitationKeys();
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity, invitationKeys: keys);
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        var outsiderToken = Token(key, Guid.NewGuid().ToString("N"));
        var invitedToken = Token(key, Guid.NewGuid().ToString("N"), includeMfa: false);
        using var ownerResponse = await Send(client, ownerToken, "invite-owner", "Owner");
        using var outsiderResponse = await Send(client, outsiderToken, "invite-outsider", "Outsider");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var outsider = (await outsiderResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        using var rolesResponse = await GetTenant(client, "/v1/roles", "Bearer", ownerToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, rolesResponse.StatusCode);
        var roles = (await rolesResponse.Content.ReadFromJsonAsync<RoleResponse[]>())!;
        Assert.All(roles.SelectMany(role => role.Permissions), permission =>
            Assert.False(permission.StartsWith("apikey.", StringComparison.Ordinal) || permission.StartsWith("webhook.", StringComparison.Ordinal)));
        using var permissionsResponse = await GetTenant(client, "/v1/permissions", "Bearer", ownerToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, permissionsResponse.StatusCode);
        var permissions = (await permissionsResponse.Content.ReadFromJsonAsync<PermissionResponse[]>())!;
        Assert.Contains(permissions, permission => permission.Code == PermissionCodes.Tenant.InvitationWrite);
        Assert.DoesNotContain(permissions, permission => permission.Code.StartsWith("apikey.", StringComparison.Ordinal) || permission.Code.StartsWith("webhook.", StringComparison.Ordinal));
        var request = new CreateInvitationRequest("verified@example.invalid", roles.Single(x => x.Code == RoleCodes.User).Id, DateTimeOffset.UtcNow.AddDays(1));
        using var invalidRole = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null,
            request with { RoleId = roles.Single(x => x.Code == RoleCodes.Owner).Id }, "bad-role");
        Assert.Equal(HttpStatusCode.BadRequest, invalidRole.StatusCode);
        using var invalidEmail = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null,
            request with { Email = "invalid" }, "bad-email");
        Assert.Equal(HttpStatusCode.BadRequest, invalidEmail.StatusCode);
        Assert.Contains("urn:identity:errors:invalid-invitation", await invalidEmail.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var invalidExpiration = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null,
            request with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) }, "bad-expiration");
        Assert.Equal(HttpStatusCode.BadRequest, invalidExpiration.StatusCode);
        Assert.Contains("urn:identity:errors:invalid-invitation", await invalidExpiration.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var first = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null, request, "invitation-http");
        using var replay = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null, request, "invitation-http");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("no-store", first.Headers.CacheControl!.ToString());
        var responseBody = await first.Content.ReadAsStringAsync();
        Assert.DoesNotContain("token", responseBody, StringComparison.OrdinalIgnoreCase);
        var invitation = (await first.Content.ReadFromJsonAsync<InvitationResponse>())!;
        Assert.Equal("\"0\"", first.Headers.ETag!.ToString());
        using var outsiderList = await GetTenant(client, "/v1/invitations", "Bearer", outsiderToken, outsider.OrganizationId);
        Assert.Empty((await outsiderList.Content.ReadFromJsonAsync<PageResponse<InvitationResponse>>())!.Items);
        using var foreignList = await GetTenant(client, "/v1/invitations", "Bearer", outsiderToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.NotFound, foreignList.StatusCode);
        using var ownerList = await GetTenant(client, "/v1/invitations", "Bearer", ownerToken, owner.OrganizationId);
        Assert.Contains((await ownerList.Content.ReadFromJsonAsync<PageResponse<InvitationResponse>>())!.Items, x => x.Id == invitation.Id);
        await using var db = CreateContext();
        var store = new InvitationDeliveryStore(db);
        var lease = Assert.Single(await store.ClaimAsync("test", 1, 3, TimeSpan.FromMinutes(2), CancellationToken.None));
        var email = new RecordingInvitationEmail();
        Assert.Equal(InvitationDeliveryOutcome.Sent, await new InvitationDeliveryProcessor(store, new InvitationSecretProtector(keys), email,
            new Uri("https://app.example.invalid/accept"), 3).ProcessAsync(lease, CancellationToken.None));
        var invitationToken = email.Link!.Fragment[1..];
        Assert.DoesNotContain(invitationToken, responseBody);
        using var malformed = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", invitedToken, null, null, new AcceptInvitationRequest("invalid"));
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
        identity.Verified = false;
        using var unverified = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", invitedToken, null, null, new AcceptInvitationRequest(invitationToken));
        Assert.Equal(HttpStatusCode.Forbidden, unverified.StatusCode);
        identity.Verified = true;
        identity.Fail = true;
        using var unavailable = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", invitedToken, null, null, new AcceptInvitationRequest(invitationToken));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.DoesNotContain("sensitive", await unavailable.Content.ReadAsStringAsync());
        identity.Fail = false;
        using var accepted = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", invitedToken, null, null, new AcceptInvitationRequest(invitationToken));
        using var acceptedReplay = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", invitedToken, null, null, new AcceptInvitationRequest(invitationToken));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal("no-store", accepted.Headers.CacheControl!.ToString());
        var acceptedBody = (await accepted.Content.ReadFromJsonAsync<AcceptInvitationResponse>())!;
        Assert.Equal(owner.OrganizationId, acceptedBody.OrganizationId);
        Assert.False(acceptedBody.Replayed);
        Assert.True((await acceptedReplay.Content.ReadFromJsonAsync<AcceptInvitationResponse>())!.Replayed);
        using var staleRevoke = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{invitation.Id}/revoke", ownerToken, owner.OrganizationId, "\"0\"", null);
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleRevoke.StatusCode);
        using var createSecond = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null,
            request with { Email = "other@example.invalid" }, "second-invite");
        var second = (await createSecond.Content.ReadFromJsonAsync<InvitationResponse>())!;
        using var foreignRevoke = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{second.Id}/revoke", outsiderToken, owner.OrganizationId, "\"0\"", null);
        Assert.Equal(HttpStatusCode.NotFound, foreignRevoke.StatusCode);
        using var revoke = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{second.Id}/revoke", ownerToken, owner.OrganizationId, "\"0\"", null);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        Assert.False((await revoke.Content.ReadFromJsonAsync<RevokeInvitationResponse>())!.AlreadyRevoked);
        using var revokeReplay = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{second.Id}/revoke", ownerToken, owner.OrganizationId, "\"1\"", null);
        Assert.True((await revokeReplay.Content.ReadFromJsonAsync<RevokeInvitationResponse>())!.AlreadyRevoked);
        Assert.False(await db.OutboxSecrets.AnyAsync(x => x.InvitationId == second.Id));
        keys.Fail = true;
        using var unavailableKey = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null,
            request with { Email = "key-error@example.invalid" }, "key-error");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailableKey.StatusCode);
        Assert.DoesNotContain("private", await unavailableKey.Content.ReadAsStringAsync());
    }

    /// <summary>Verifies invitation routes are unavailable when the feature is disabled.</summary>
    [Fact]
    public async Task InvitationRoutesRemainDisabledUnlessExplicitlyEnabled()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        using var response = await Get(client, "/v1/invitations", Token(key, Guid.NewGuid().ToString("N")));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>Verifies administrator invitation acceptance follows the configured MFA policy.</summary>
    /// <param name="mfaRequired">Whether the API requires MFA.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdministratorInvitationAcceptanceAndReplayFollowMfaPolicy(bool mfaRequired)
    {
        using var key = RSA.Create(2048);
        var keys = new FakeInvitationKeys();
        using var factory = CreateFactory(key, new FakeIdentityProvider(), invitationKeys: keys, mfaRequired: mfaRequired);
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "admin-invite-owner", "Owner");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        using var rolesResponse = await GetTenant(client, "/v1/roles", "Bearer", ownerToken, owner.OrganizationId);
        var roles = (await rolesResponse.Content.ReadFromJsonAsync<RoleResponse[]>())!;
        var request = new CreateInvitationRequest("verified@example.invalid", roles.Single(x => x.Code == RoleCodes.Admin).Id, DateTimeOffset.UtcNow.AddDays(1));
        using var created = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null, request, "admin-invitation");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var invitation = (await created.Content.ReadFromJsonAsync<InvitationResponse>())!;
        await using var db = CreateContext();
        var store = new InvitationDeliveryStore(db);
        var lease = Assert.Single(await store.ClaimAsync("test", 1, 3, TimeSpan.FromMinutes(2), CancellationToken.None));
        var email = new RecordingInvitationEmail();
        Assert.Equal(InvitationDeliveryOutcome.Sent, await new InvitationDeliveryProcessor(store, new InvitationSecretProtector(keys), email,
            new Uri("https://app.example.invalid/accept"), 3).ProcessAsync(lease, CancellationToken.None));
        var subject = Guid.NewGuid().ToString("N");
        var body = new AcceptInvitationRequest(email.Link!.Fragment[1..]);
        var withoutMfa = Token(key, subject, includeMfa: false);
        using var denied = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", withoutMfa, null, null, body);
        Assert.Equal(mfaRequired ? HttpStatusCode.Forbidden : HttpStatusCode.OK, denied.StatusCode);
        if (mfaRequired)
        {
            Assert.Contains("mfa-required", await denied.Content.ReadAsStringAsync());
            Assert.Equal("pending", (await db.Invitations.AsNoTracking().SingleAsync(x => x.Id == invitation.Id)).Status);
            using var accepted = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", Token(key, subject), null, null, body);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        }
        using var deniedReplay = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", withoutMfa, null, null, body);
        Assert.Equal(mfaRequired ? HttpStatusCode.Forbidden : HttpStatusCode.OK, deniedReplay.StatusCode);
    }

}
