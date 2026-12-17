using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CreateOrganizationResponse = Identity.Contracts.V1.Onboarding.CreateOrganizationResponse;

namespace Identity.IntegrationTests.Features.Onboarding;

/// <summary>Verifies onboarding HTTP authentication, validation, and rate limiting.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class OnboardingHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Verifies bearer-authenticated registration and replay use the trusted provider profile.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ValidBearerCreatesAndReplaysRegistrationWithoutTrustingClientProfile()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        using var health = await client.GetAsync("/health");
        using var alive = await client.GetAsync("/alive");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        var subject = Guid.NewGuid().ToString("N");
        var token = Token(key, subject);
        using var first = await Send(client, token, "request-1", " Example ");
        using var replay = await Send(client, token, "request-1", "Example");
        using var conflict = await Send(client, token, "request-1", "Different");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal("no-store", first.Headers.CacheControl!.ToString());
        Assert.True(first.Headers.Contains("X-Correlation-Id"));
        var created = await first.Content.ReadFromJsonAsync<CreateOrganizationResponse>();
        Assert.NotNull(created);
        Assert.NotEqual(Guid.Empty, created.UserId);
        Assert.NotEqual(Guid.Empty, created.OrganizationId);
        Assert.NotEqual(Guid.Empty, created.MembershipId);
        Assert.Equal(created, await replay.Content.ReadFromJsonAsync<CreateOrganizationResponse>());
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        await using var db = CreateContext();
        var user = await db.Users.SingleAsync(x => x.Id == created.UserId);
        Assert.Equal(FakeIdentityProvider.EmailFor(subject), user.Email);
        Assert.Equal("Example", (await db.Organizations.SingleAsync(x => x.Id == created.OrganizationId)).Name);
        Assert.Equal(3, await db.AuditRecords.CountAsync(x => x.OrganizationId == created.OrganizationId));
    }

    /// <summary>Verifies authenticated cross-device recovery and safe acknowledgement over HTTP.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CreationAttemptCanBeRecoveredAndAcknowledged()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        var otherToken = Token(key, Guid.NewGuid().ToString("N"));

        async Task<HttpResponseMessage> Request(HttpMethod method, string path, string? bearer, object? body = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (bearer is not null)
                request.Headers.Authorization = new("Bearer", bearer);
            if (body is not null)
                request.Content = JsonContent.Create(body);
            return await client.SendAsync(request);
        }

        const string path = "/v1/organization-creation-attempt";
        using var anonymous = await Request(HttpMethod.Get, path, null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var started = await Request(HttpMethod.Post, path, token, new { organizationName = "Recovery" });
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        using var startJson = System.Text.Json.JsonDocument.Parse(await started.Content.ReadAsStringAsync());
        Assert.True(startJson.RootElement.GetProperty("started").GetBoolean());
        var attemptKey = startJson.RootElement.GetProperty("attempt").GetProperty("key").GetString()!;
        using var concurrent = await Request(HttpMethod.Post, path, token, new { organizationName = "Other" });
        using var concurrentJson = System.Text.Json.JsonDocument.Parse(await concurrent.Content.ReadAsStringAsync());
        Assert.False(concurrentJson.RootElement.GetProperty("started").GetBoolean());
        Assert.Equal(attemptKey, concurrentJson.RootElement.GetProperty("attempt").GetProperty("key").GetString());
        using var other = await Request(HttpMethod.Get, path, otherToken);
        using var otherJson = System.Text.Json.JsonDocument.Parse(await other.Content.ReadAsStringAsync());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, otherJson.RootElement.GetProperty("attempt").ValueKind);

        using var created = await Send(client, token, attemptKey, "Recovery");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var organization = await created.Content.ReadFromJsonAsync<CreateOrganizationResponse>();
        using var recovered = await Request(HttpMethod.Get, path, token);
        using var recoveredJson = System.Text.Json.JsonDocument.Parse(await recovered.Content.ReadAsStringAsync());
        Assert.Equal(organization!.OrganizationId, recoveredJson.RootElement.GetProperty("attempt").GetProperty("organizationId").GetGuid());
        using var stale = await Request(HttpMethod.Delete, $"{path}/{attemptKey}?completed=false", token);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var acknowledged = await Request(HttpMethod.Delete, $"{path}/{attemptKey}?completed=true", token);
        Assert.Equal(HttpStatusCode.NoContent, acknowledged.StatusCode);
        using var delayed = await Send(client, token, attemptKey, "Recovery");
        Assert.Equal(HttpStatusCode.Conflict, delayed.StatusCode);
    }

    /// <summary>Enterprise identities cannot create an initial account without an invitation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task EnterpriseIdentityRequiresInvitationForOnboarding()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider { Connection = "customer-connection" };
        using var factory = CreateFactory(key, identity, invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true);
        using var client = CreateClient(factory);
        var subject = Guid.NewGuid().ToString("N");
        var token = Token(key, subject);
        using var rejected = await Send(client, token, "sso-onboarding", "Example");
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Contains("invitation-required", await rejected.Content.ReadAsStringAsync());
        await using var db = CreateContext();
        Assert.False(await db.ExternalIdentities.AnyAsync(x => x.Subject == subject));

        identity.Connection = "test-connection";
        using var accepted = await Send(client, token, "sso-onboarding", "Example");
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
    }

    /// <summary>Rejects a different provider identity with an already registered email without linking it.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RegisteredEmailConflictDoesNotLinkAnotherIdentity()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider { Email = $"{Guid.NewGuid():N}@example.invalid" };
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var originalSubject = Guid.NewGuid().ToString("N");
        var otherSubject = Guid.NewGuid().ToString("N");
        using var first = await Send(client, Token(key, originalSubject), "original", "Original");
        using var conflict = await Send(client, Token(key, otherSubject), "other", "Other");
        using var replay = await Send(client, Token(key, originalSubject), "original", "Original");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("urn:identity:errors:email-already-registered", await conflict.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        await using var db = CreateContext();
        Assert.False(await db.ExternalIdentities.AnyAsync(x => x.Subject == otherSubject));
    }

    /// <summary>Rejects already-issued tokens after the linked account is disabled, including onboarding replay.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DisabledAccountCannotUseAnExistingToken()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var first = await Send(client, token, "blocked-replay", "Example");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var created = await first.Content.ReadFromJsonAsync<CreateOrganizationResponse>();
        Assert.NotNull(created);

        await using var db = CreateContext();
        await db.Users.Where(x => x.Id == created.UserId).ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "disabled"));
        using var currentUser = await Get(client, "/v1/me", token);
        using var replay = await Send(client, token, "blocked-replay", "Example");
        Assert.Equal(HttpStatusCode.Unauthorized, currentUser.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal(1, identity.Calls);
    }

    /// <summary>Verifies invalid requests and provider failures return non-disclosing problem details.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ValidationAndProviderFailuresReturnSafeProblemDetails()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider { Verified = false };
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var noKey = await Send(client, token, null, "Name");
        using var invalidName = await Send(client, token, "invalid-name", " ");
        using var unverified = await Send(client, token, "unverified", "Name");
        identity.Fail = true;
        using var unavailable = await Send(client, token, "unavailable", "Name");
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidName.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unverified.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal("30", unavailable.Headers.RetryAfter!.ToString());
        Assert.DoesNotContain("sensitive", await unavailable.Content.ReadAsStringAsync());
        Assert.Contains("correlationId", await unavailable.Content.ReadAsStringAsync());
        Assert.Equal(2, identity.Calls);
    }

    /// <summary>Allows retry with the same access token and idempotency key after provider-side verification.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RegistrationCanBeRetriedAfterProviderVerification()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider { Verified = false };
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var unverified = await Send(client, token, "verification-retry", "Example");
        Assert.Equal(HttpStatusCode.Forbidden, unverified.StatusCode);
        Assert.Contains("identity-not-verified", await unverified.Content.ReadAsStringAsync());

        identity.Verified = true;
        using var created = await Send(client, token, "verification-retry", "Example");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.NotNull(await created.Content.ReadFromJsonAsync<CreateOrganizationResponse>());
        Assert.Equal(2, identity.Calls);
    }

    /// <summary>Verifies anonymous and authenticated onboarding requests have separate rate-limit quotas.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RateLimitsAnonymousAndAuthenticatedRequestsSeparately()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity, anonymousLimit: 2, authenticatedLimit: 2);
        using var client = CreateClient(factory);
        using var first = await Send(client, null, null, "Name");
        using var second = await Send(client, null, null, "Name");
        using var limited = await Send(client, null, null, "Name");
        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var authFirst = await Send(client, token, null, "Name");
        using var authSecond = await Send(client, token, null, "Name");
        using var authLimited = await Send(client, token, null, "Name");
        Assert.Equal(HttpStatusCode.BadRequest, authFirst.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, authSecond.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, authLimited.StatusCode);
        Assert.Equal(0, identity.Calls);
    }

}
