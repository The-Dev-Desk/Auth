using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Delivery;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Contracts.V1.Catalog;
using Identity.Contracts.V1.Invitations;
using Identity.Contracts.V1.Pagination;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Invitations.Delivery;
using Identity.Infrastructure.Persistence.Entities;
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
    /// <summary>Checks that anonymous preparation discloses guidance only for a valid active invitation.</summary>
    [Fact]
    public async Task PreparationRequiresAnActiveInvitationSecret()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider(), invitationKeys: new FakeInvitationKeys());
        using var client = CreateClient(factory);
        using var ownerResponse = await Send(client, Token(key, Guid.NewGuid().ToString("N")), "prepare-owner", "Prepare org");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var id = Guid.NewGuid();
        var secret = RandomNumberGenerator.GetBytes(32);
        await using var db = CreateContext();
        var invitation = new Invitation
        {
            Id = id, OrganizationId = owner.OrganizationId, Email = "member@example.invalid",
            NormalizedEmail = "MEMBER@EXAMPLE.INVALID", RoleCode = RoleCodes.User,
            CreatedByUserId = owner.UserId, TokenHash = SHA256.HashData(secret),
            Status = "pending", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
        };
        db.Add(invitation);
        await db.SaveChangesAsync();

        using var wrong = await client.PostAsJsonAsync("/v1/invitations/prepare",
            new PrepareInvitationRequest { Token = InvitationToken.Encode(id, RandomNumberGenerator.GetBytes(32)) });
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
        using var valid = await client.PostAsJsonAsync("/v1/invitations/prepare",
            new PrepareInvitationRequest { Token = InvitationToken.Encode(id, secret) });
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.True(valid.Headers.CacheControl?.NoStore);
        Assert.Equal(new PrepareInvitationResponse(invitation.Email, "unknown"),
            await valid.Content.ReadFromJsonAsync<PrepareInvitationResponse>());

        invitation.Status = "accepted";
        invitation.AcceptedByUserId = owner.UserId;
        invitation.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        using var replay = await client.PostAsJsonAsync("/v1/invitations/prepare",
            new PrepareInvitationRequest { Token = InvitationToken.Encode(id, secret) });
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(new PrepareInvitationResponse(null, "accepted"),
            await replay.Content.ReadFromJsonAsync<PrepareInvitationResponse>());

        invitation.Status = "pending";
        invitation.AcceptedByUserId = null;
        await db.SaveChangesAsync();
        using var expired = await client.PostAsJsonAsync("/v1/invitations/prepare",
            new PrepareInvitationRequest { Token = InvitationToken.Encode(id, secret) });
        Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
        invitation.ExpiresAt = DateTimeOffset.UtcNow.AddDays(1);
        invitation.Status = "revoked";
        await db.SaveChangesAsync();
        using var revoked = await client.PostAsJsonAsync("/v1/invitations/prepare",
            new PrepareInvitationRequest { Token = InvitationToken.Encode(id, secret) });
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);

        invitation.Status = "pending";
        var organization = await db.Organizations.SingleAsync(x => x.Id == owner.OrganizationId);
        organization.Status = "archived";
        organization.ArchivedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        using var archived = await client.PostAsJsonAsync("/v1/invitations/prepare",
            new PrepareInvitationRequest { Token = InvitationToken.Encode(id, secret) });
        Assert.Equal(HttpStatusCode.NotFound, archived.StatusCode);
    }

    /// <summary>Verifies invitation filters respect status, effective expiry, and tenant boundaries.</summary>
    [Fact]
    public async Task InvitationFiltersApplyBeforePagingAndRejectInvalidInput()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider(), invitationKeys: new FakeInvitationKeys());
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var response = await Send(client, token, "filter-owner", "Filter org");
        var owner = (await response.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        await using var db = CreateContext();
        var expiredId = Guid.NewGuid();
        db.Add(new Invitation
        {
            Id = expiredId,
            OrganizationId = owner.OrganizationId,
            Email = "Expired@Example.invalid",
            NormalizedEmail = "EXPIRED@EXAMPLE.INVALID",
            RoleCode = RoleCodes.User,
            CreatedByUserId = owner.UserId,
            TokenHash = new byte[32],
            Status = "pending",
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        db.Add(new Invitation
        {
            Id = Guid.NewGuid(),
            OrganizationId = owner.OrganizationId,
            Email = "Revoked@Example.invalid",
            NormalizedEmail = "REVOKED@EXAMPLE.INVALID",
            RoleCode = RoleCodes.User,
            CreatedByUserId = owner.UserId,
            TokenHash = new byte[32],
            Status = "revoked",
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
        });
        await db.SaveChangesAsync();
        try
        {
            using var filtered = await GetTenant(client, "/v1/invitations?view=history&status=expired&email=EXPIRED", "Bearer", token, owner.OrganizationId);
            Assert.Equal(HttpStatusCode.OK, filtered.StatusCode);
            Assert.Equal(expiredId, Assert.Single((await filtered.Content.ReadFromJsonAsync<PageResponse<InvitationResponse>>())!.Items).Id);
            using var none = await GetTenant(client, "/v1/invitations?view=pending&status=expired", "Bearer", token, owner.OrganizationId);
            Assert.Empty((await none.Content.ReadFromJsonAsync<PageResponse<InvitationResponse>>())!.Items);
            using var invalid = await GetTenant(client, "/v1/invitations?status=unknown", "Bearer", token, owner.OrganizationId);
            using var duplicate = await GetTenant(client, "/v1/invitations?email=a&email=b", "Bearer", token, owner.OrganizationId);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        }
        finally
        {
            await db.Invitations.Where(x => x.Id == expiredId).ExecuteDeleteAsync();
        }
    }

    /// <summary>Retains an invitation when a different identity presents an already registered email.</summary>
    [Fact]
    public async Task EmailConflictRetainsInvitationForOriginalIdentity()
    {
        using var key = RSA.Create(2048);
        var keys = new FakeInvitationKeys();
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity, invitationKeys: keys);
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "owner", "Owner");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var invitedEmail = $"{Guid.NewGuid():N}@example.invalid";
        identity.Email = invitedEmail;
        var originalToken = Token(key, Guid.NewGuid().ToString("N"));
        using var originalResponse = await Send(client, originalToken, "original", "Original");
        Assert.Equal(HttpStatusCode.Created, originalResponse.StatusCode);
        var unrelatedSubject = Guid.NewGuid().ToString("N");
        var unrelatedToken = Token(key, unrelatedSubject);
        using var rolesResponse = await GetTenant(client, "/v1/roles", "Bearer", ownerToken, owner.OrganizationId);
        var roles = (await rolesResponse.Content.ReadFromJsonAsync<RoleResponse[]>())!;
        var request = new CreateInvitationRequest(invitedEmail, roles.Single(x => x.Code == RoleCodes.User).Id, DateTimeOffset.UtcNow.AddDays(1));
        using var created = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null, request, "conflict-invitation");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var invitation = (await created.Content.ReadFromJsonAsync<InvitationResponse>())!;
        await using var db = CreateContext();
        var secret = await db.OutboxSecrets.AsNoTracking().SingleAsync(x => x.InvitationId == invitation.Id);
        var plaintext = await new InvitationSecretProtector(keys).UnprotectAsync(owner.OrganizationId, invitation.Id, secret.MessageId,
            new ProtectedInvitationSecret(secret.KeyVersion, secret.Nonce, secret.Ciphertext, secret.Tag), CancellationToken.None);
        string invitationToken;
        try { invitationToken = InvitationToken.Encode(invitation.Id, plaintext); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
        using var conflict = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", unrelatedToken, null, null, new AcceptInvitationRequest(invitationToken));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("urn:identity:errors:email-already-registered", await conflict.Content.ReadAsStringAsync());
        Assert.False(await db.ExternalIdentities.AnyAsync(x => x.Subject == unrelatedSubject));
        Assert.Equal("pending", (await db.Invitations.AsNoTracking().SingleAsync(x => x.Id == invitation.Id)).Status);
        using var accepted = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", originalToken, null, null, new AcceptInvitationRequest(invitationToken));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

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
        var invitedEmail = $"{Guid.NewGuid():N}@example.invalid";
        identity.Email = invitedEmail;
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
        var request = new CreateInvitationRequest(invitedEmail, roles.Single(x => x.Code == RoleCodes.User).Id, DateTimeOffset.UtcNow.AddDays(1));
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
        var oldInvitationToken = email.Link!.Fragment[1..];
        using var foreignResend = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{invitation.Id}/resend", outsiderToken,
            owner.OrganizationId, "\"0\"", null, "foreign-resend");
        Assert.Equal(HttpStatusCode.NotFound, foreignResend.StatusCode);
        using var missingVersion = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{invitation.Id}/resend", ownerToken,
            owner.OrganizationId, null, null, "missing-version");
        Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
        using var resend = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{invitation.Id}/resend", ownerToken,
            owner.OrganizationId, "\"0\"", null, "resend-http");
        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);
        Assert.Equal("\"1\"", resend.Headers.ETag!.ToString());
        using var resendReplay = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{invitation.Id}/resend", ownerToken,
            owner.OrganizationId, "\"0\"", null, "resend-http");
        Assert.Equal(HttpStatusCode.OK, resendReplay.StatusCode);
        using var resendTooSoon = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{invitation.Id}/resend", ownerToken,
            owner.OrganizationId, "\"1\"", null, "resend-too-soon");
        Assert.Equal(HttpStatusCode.TooManyRequests, resendTooSoon.StatusCode);
        using var oldLink = await Mutate(client, HttpMethod.Post, "/v1/invitations/accept", invitedToken, null, null, new AcceptInvitationRequest(oldInvitationToken));
        Assert.Equal(HttpStatusCode.NotFound, oldLink.StatusCode);
        var newLease = Assert.Single(await store.ClaimAsync("test", 1, 3, TimeSpan.FromMinutes(2), CancellationToken.None));
        Assert.Equal(InvitationDeliveryOutcome.Sent, await new InvitationDeliveryProcessor(store, new InvitationSecretProtector(keys), email,
            new Uri("https://app.example.invalid/accept"), 3).ProcessAsync(newLease, CancellationToken.None));
        var invitationToken = email.Link!.Fragment[1..];
        Assert.NotEqual(oldInvitationToken, invitationToken);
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
        using var revokedResend = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{second.Id}/resend", ownerToken,
            owner.OrganizationId, "\"1\"", null, "revoked-resend");
        Assert.Equal(HttpStatusCode.Conflict, revokedResend.StatusCode);
        Assert.False(await db.OutboxSecrets.AnyAsync(x => x.InvitationId == second.Id));
        using var expiredCreation = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null,
            request with { Email = "expired@example.invalid" }, "expired-invite");
        var expiredId = (await expiredCreation.Content.ReadFromJsonAsync<InvitationResponse>())!.Id;
        await db.Invitations.Where(x => x.Id == expiredId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        using var expiredResend = await Mutate(client, HttpMethod.Post, $"/v1/invitations/{expiredId}/resend", ownerToken,
            owner.OrganizationId, "\"0\"", null, "expired-resend");
        Assert.Equal(HttpStatusCode.Conflict, expiredResend.StatusCode);
        using var pendingCreation = await Mutate(client, HttpMethod.Post, "/v1/invitations", ownerToken, owner.OrganizationId, null,
            request with { Email = "pending@example.invalid" }, "pending-invite");
        var pendingId = (await pendingCreation.Content.ReadFromJsonAsync<InvitationResponse>())!.Id;
        using var pendingList = await GetTenant(client, "/v1/invitations?view=pending", "Bearer", ownerToken, owner.OrganizationId);
        Assert.Equal(pendingId, Assert.Single((await pendingList.Content.ReadFromJsonAsync<PageResponse<InvitationResponse>>())!.Items).Id);
        using var historyList = await GetTenant(client, "/v1/invitations?view=history", "Bearer", ownerToken, owner.OrganizationId);
        var history = (await historyList.Content.ReadFromJsonAsync<PageResponse<InvitationResponse>>())!.Items;
        Assert.Equal(3, history.Count);
        Assert.Contains(history, x => x.Id == expiredId && x.Status == "expired");
        Assert.Contains(history, x => x.Id == second.Id && x.Status == "revoked");
        Assert.Contains(history, x => x.Id == invitation.Id && x.Status == "accepted");
        using var invalidView = await GetTenant(client, "/v1/invitations?view=pending&view=history", "Bearer", ownerToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.BadRequest, invalidView.StatusCode);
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
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity, invitationKeys: keys, mfaRequired: mfaRequired);
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, ownerToken, "admin-invite-owner", "Owner");
        var invitedEmail = $"{Guid.NewGuid():N}@example.invalid";
        identity.Email = invitedEmail;
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        using var rolesResponse = await GetTenant(client, "/v1/roles", "Bearer", ownerToken, owner.OrganizationId);
        var roles = (await rolesResponse.Content.ReadFromJsonAsync<RoleResponse[]>())!;
        var request = new CreateInvitationRequest(invitedEmail, roles.Single(x => x.Code == RoleCodes.Admin).Id, DateTimeOffset.UtcNow.AddDays(1));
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
