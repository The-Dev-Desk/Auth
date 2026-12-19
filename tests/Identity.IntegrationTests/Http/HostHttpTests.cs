using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Identity.Api;
using Identity.Api.Hosting;
using Identity.Contracts.V1.Organizations;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using CreateOrganizationRequest = Identity.Contracts.V1.Onboarding.CreateOrganizationRequest;
using CreateOrganizationResponse = Identity.Contracts.V1.Onboarding.CreateOrganizationResponse;

namespace Identity.IntegrationTests.Http;

/// <summary>Tests the HTTP host's endpoint surface, authentication, rate limiting, and tenant policies.</summary>
/// <param name="fixture">The shared database fixture used by the HTTP test base.</param>
[Collection(DatabaseCollection.Name)]
public sealed class HostHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Allows a trusted human without MFA while retaining tenant isolation and authentication.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task OptionalMfaAllowsOnboardingAndTenantAccessWithoutBypassingAuthorization()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity, mfaRequired: null);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"), includeMfa: false);
        using var created = await Send(client, token, "optional-mfa-onboarding", "Optional MFA");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var organization = (await created.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;

        using var read = await GetTenant(client, $"/v1/organizations/{organization.OrganizationId:D}", "Bearer", token, organization.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var additional = await Mutate(client, HttpMethod.Post, "/v1/organizations", token, null, null,
            new Identity.Contracts.V1.Organizations.CreateOrganizationRequest("Additional"), "optional-mfa-additional");
        Assert.Equal(HttpStatusCode.Created, additional.StatusCode);
        using var outsider = await GetTenant(client, $"/v1/organizations/{organization.OrganizationId:D}", "Bearer",
            Token(key, Guid.NewGuid().ToString("N"), includeMfa: false), organization.OrganizationId);
        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
        using var machine = await Send(client, Token(key, "client@clients", includeMfa: false), "optional-mfa-machine", "Machine");
        Assert.Equal(HttpStatusCode.Forbidden, machine.StatusCode);
        using var untrusted = await Send(client, Token(key, Guid.NewGuid().ToString("N"), includeMfa: false, clientId: "other-client"),
            "optional-mfa-client", "Untrusted");
        Assert.Equal(HttpStatusCode.Forbidden, untrusted.StatusCode);
        identity.Verified = false;
        using var unverified = await Send(client, Token(key, Guid.NewGuid().ToString("N"), includeMfa: false), "optional-mfa-unverified", "Unverified");
        Assert.Equal(HttpStatusCode.Forbidden, unverified.StatusCode);
        Assert.Contains("identity-not-verified", await unverified.Content.ReadAsStringAsync());
    }

    private static readonly string[] sourceArray =
        [
            "* /alive",
            "* /health",
            "DELETE /v1/memberships/{membershipId:guid}",
            "DELETE /v1/memberships/{membershipId:guid}/self",
            "DELETE /v1/organization-creation-attempt/{key}",
            "GET /openapi/{documentName}.json",
            "GET /v1/audit-records",
            "GET /v1/capabilities",
            "GET /v1/invitations",
            "GET /v1/me/",
            "GET /v1/me/display-name",
            "GET /v1/me/archived-organizations",
            "GET /v1/me/organizations",
            "GET /v1/me/organizations/{organizationId:guid}",
            "GET /v1/memberships",
            "GET /v1/organization-creation-attempt/",
            "GET /v1/organizations/{organizationId:guid}",
            "GET /v1/organizations/{organizationId:guid}/member-count",
            "GET /v1/permissions",
            "GET /v1/roles",
            "GET /v1/users",
            "GET /v1/users/{userId:guid}",
            "PATCH /v1/memberships/{membershipId:guid}",
            "PATCH /v1/organizations/{organizationId:guid}",
            "POST /v1/invitations/",
            "POST /v1/invitations/accept",
            "POST /v1/invitations/prepare",
            "POST /v1/invitations/{invitationId:guid}/resend",
            "POST /v1/invitations/{invitationId:guid}/revoke",
            "POST /v1/me/registration",
            "POST /v1/onboarding/organizations",
            "POST /v1/organization-creation-attempt/",
            "POST /v1/organizations",
            "POST /v1/organizations/{organizationId:guid}/archive",
            "POST /v1/organizations/{organizationId:guid}/ownership-transfers",
            "POST /v1/organizations/{organizationId:guid}/restore",
            "PUT /v1/me/display-name"
        ];

    /// <summary>Applies consistent organization-name and problem-response validation across onboarding and organization endpoints.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task OrganizationNameValidationAndProblemsAreConsistentAcrossEndpoints()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var initial = await Send(client, token, "name-test-owner", "Initial");
        Assert.Equal(HttpStatusCode.Created, initial.StatusCode);
        var organization = (await initial.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var path = $"/v1/organizations/{organization.OrganizationId:D}";

        foreach (var name in new[] { "", "  ", new string('a', 201), "bad\nname" })
        {
            using var onboarding = await Send(client, token, "name-test-onboarding", name);
            using var create = await Mutate(client, HttpMethod.Post, "/v1/organizations", token, null, null,
                new Identity.Contracts.V1.Organizations.CreateOrganizationRequest(name), "name-test-create");
            using var rename = await Mutate(client, HttpMethod.Patch, path, token, organization.OrganizationId, "\"0\"",
                new UpdateOrganizationRequest(name));

            foreach (var response in new[] { onboarding, create, rename })
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>();
                Assert.NotNull(problem);
                Assert.Equal(400, problem.Status);
                Assert.Equal("urn:identity:errors:invalid-organization-name", problem.Type);
                Assert.Equal("Invalid organization name", problem.Title);
                Assert.True(problem.Extensions.ContainsKey("correlationId"));
            }
        }

        using var invalidKey = await Send(client, token, null, " ");
        Assert.Contains("urn:identity:errors:invalid-idempotency-key", await invalidKey.Content.ReadAsStringAsync());
        using var missingVersion = await Mutate(client, HttpMethod.Patch, path, token, organization.OrganizationId, null,
            new UpdateOrganizationRequest(" "));
        Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);
        Assert.Equal(1, identity.Calls);

        var maxLengthName = $" {new string('a', 200)} ";
        using var created = await Mutate(client, HttpMethod.Post, "/v1/organizations", token, null, null,
            new Identity.Contracts.V1.Organizations.CreateOrganizationRequest(maxLengthName), "name-test-max");
        using var renamed = await Mutate(client, HttpMethod.Patch, path, token, organization.OrganizationId, "\"0\"",
            new UpdateOrganizationRequest(maxLengthName));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
    }

    /// <summary>Rejects invalid tokens and insecure requests before invoking the identity provider.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task InvalidTokensAndInsecureRequestsCannotReachProvider()
    {
        using var key = RSA.Create(2048);
        using var otherKey = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var subject = Guid.NewGuid().ToString("N");
        using var missing = await Send(client, null, "missing", "Name");
        using var wrongIssuer = await Send(client, Token(key, subject, issuer: "https://identity.example.invalid"), "issuer", "Name");
        using var wrongAudience = await Send(client, Token(key, subject, audience: "other"), "audience", "Name");
        using var trailingAudience = await Send(client, Token(key, subject, audience: Audience.TrimEnd('/')), "audience-slash", "Name");
        using var wrongKey = await Send(client, Token(otherKey, subject), "signature", "Name");
        using var expired = await Send(client, Token(key, subject, expires: DateTime.UtcNow.AddMinutes(-5)), "expired", "Name");
        using var invalidSubject = await Send(client, Token(key, "../unsafe"), "subject", "Name");
        Assert.All([missing, wrongIssuer, wrongAudience, trailingAudience, wrongKey, expired, invalidSubject],
            response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        using var insecure = new HttpRequestMessage(HttpMethod.Post, "http://localhost/v1/onboarding/organizations")
        {
            Content = JsonContent.Create(new CreateOrganizationRequest("Name"))
        };
        insecure.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, subject));
        insecure.Headers.Add("Idempotency-Key", "insecure");
        using var insecureResponse = await client.SendAsync(insecure);
        Assert.Equal(HttpStatusCode.BadRequest, insecureResponse.StatusCode);
        Assert.Equal(0, identity.Calls);
    }

    /// <summary>Applies the dedicated mutation rate-limit policy to every tenant mutation endpoint.</summary>
    [Fact]
    public void AllTenantMutationEndpointsUseTheSeparateMutationPolicy()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var expected = new[]
        {
            "POST /v1/organizations/{organizationId:guid}/ownership-transfers",
            "PATCH /v1/organizations/{organizationId:guid}",
            "POST /v1/organizations/{organizationId:guid}/archive",
            "POST /v1/organizations/{organizationId:guid}/restore",
            "PATCH /v1/memberships/{membershipId:guid}",
            "DELETE /v1/memberships/{membershipId:guid}"
        };
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(method => (Route: $"{method} {endpoint.RoutePattern.RawText}", Endpoint: endpoint)))
            .Where(item => expected.Contains(item.Route, StringComparer.Ordinal))
            .ToArray();

        Assert.Equal(expected.Order(StringComparer.Ordinal), endpoints.Select(item => item.Route).Order(StringComparer.Ordinal));
        Assert.All(endpoints, item => Assert.Equal(IamHosting.TenantMutationRateLimit,
            item.Endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName));
    }

    /// <summary>Allows routine reads independently of the stricter onboarding budget.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RoutineReadsHaveAnIndependentDefaultBudget()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider(), authenticatedLimit: 2);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        for (var i = 0; i < 120; i++)
        {
            using var response = await client.GetAsync("/v1/capabilities");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using var limitedRead = await client.GetAsync("/v1/capabilities");
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedRead.StatusCode);

        client.DefaultRequestHeaders.Authorization = null;
        for (var i = 0; i < 10; i++)
        {
            using var response = await client.GetAsync("/v1/capabilities");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        using var limitedAnonymousRead = await client.GetAsync("/v1/capabilities");
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedAnonymousRead.StatusCode);

        using var first = await Send(client, token, null, "Name");
        using var second = await Send(client, token, null, "Name");
        using var limitedOnboarding = await Send(client, token, null, "Name");
        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedOnboarding.StatusCode);
    }

    /// <summary>Assigns routine portal reads to the separate read policy.</summary>
    [Fact]
    public void RoutinePortalReadsUseTheReadPolicy()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider(), invitationKeys: new FakeInvitationKeys());
        using var client = CreateClient(factory);
        var expected = new[]
        {
            "GET /v1/me/", "GET /v1/me/display-name", "GET /v1/me/organizations",
            "GET /v1/me/organizations/{organizationId:guid}", "GET /v1/me/archived-organizations",
            "GET /v1/organizations/{organizationId:guid}", "GET /v1/capabilities", "GET /v1/roles",
            "GET /v1/permissions", "GET /v1/users", "GET /v1/users/{userId:guid}", "GET /v1/memberships",
            "GET /v1/invitations", "GET /v1/audit-records"
        };
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(method => (Route: $"{method} {endpoint.RoutePattern.RawText}", Endpoint: endpoint)))
            .Where(item => expected.Contains(item.Route, StringComparer.Ordinal))
            .ToArray();
        Assert.Equal(expected.Order(StringComparer.Ordinal), endpoints.Select(item => item.Route).Order(StringComparer.Ordinal));
        Assert.All(endpoints, item => Assert.Equal(IamHosting.ReadRateLimit,
            item.Endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName));
    }

    /// <summary>Partitions mutation rate limits by caller and keeps them independent from onboarding limits.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task TenantMutationLimitsArePartitionedAndIndependentOfOnboarding()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity, anonymousLimit: 2, authenticatedLimit: 2,
            mutationAnonymousLimit: 1, mutationAuthenticatedLimit: 2);
        using var client = CreateClient(factory);
        var ownerToken = Token(key, Guid.NewGuid().ToString("N"));
        using var created = await Send(client, ownerToken, "mutation-rate-owner", "Mutation rate organization");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var organization = await created.Content.ReadFromJsonAsync<CreateOrganizationResponse>();
        Assert.NotNull(organization);
        var path = $"/v1/organizations/{organization.OrganizationId:D}/archive";

        using var first = await Mutate(client, HttpMethod.Post, path, ownerToken, organization.OrganizationId, null, null);
        using var second = await Mutate(client, HttpMethod.Delete, $"/v1/memberships/{Guid.NewGuid():D}", ownerToken, organization.OrganizationId, null, null);
        using var limited = await Mutate(client, HttpMethod.Post, path, ownerToken, organization.OrganizationId, "\"0\"", null);
        Assert.Equal((HttpStatusCode)428, first.StatusCode);
        Assert.Equal((HttpStatusCode)428, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("60", limited.Headers.RetryAfter?.ToString());
        Assert.Contains("urn:identity:errors:rate-limited", await limited.Content.ReadAsStringAsync());

        using var otherSubject = await Mutate(client, HttpMethod.Post, path, Token(key, Guid.NewGuid().ToString("N")), organization.OrganizationId, null, null);
        Assert.Equal(HttpStatusCode.NotFound, otherSubject.StatusCode);
        using var anonymous = await client.PostAsync(path, null);
        using var anonymousLimited = await client.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, anonymousLimited.StatusCode);

        using var onboarding = await Send(client, ownerToken, null, "Name");
        using var onboardingLimited = await Send(client, ownerToken, null, "Name");
        Assert.Equal(HttpStatusCode.BadRequest, onboarding.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, onboardingLimited.StatusCode);
        await using var db = CreateContext();
        Assert.Equal("active", (await db.Organizations.SingleAsync(x => x.Id == organization.OrganizationId)).Status);
        Assert.Equal(1, identity.Calls);
    }

    /// <summary>Rejects mutation rate-limit configuration outside the supported bounds during startup.</summary>
    /// <param name="anonymous">The configured anonymous mutation request limit.</param>
    /// <param name="authenticated">The configured authenticated mutation request limit.</param>
    [Theory]
    [InlineData(0, 20)]
    [InlineData(10001, 20)]
    [InlineData(10, 0)]
    [InlineData(10, 10001)]
    public void InvalidMutationRateLimitsFailStartup(int anonymous, int authenticated)
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider(), mutationAnonymousLimit: anonymous, mutationAuthenticatedLimit: authenticated);
        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("must be between 1 and 10000", exception.Message);
    }

    /// <summary>Rejects read-rate configuration outside the supported bounds during startup.</summary>
    /// <param name="anonymous">The configured anonymous read request limit.</param>
    /// <param name="authenticated">The configured authenticated read request limit.</param>
    [Theory]
    [InlineData(0, 120)]
    [InlineData(10001, 120)]
    [InlineData(10, 0)]
    [InlineData(10, 10001)]
    public void InvalidReadRateLimitsFailStartup(int anonymous, int authenticated)
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider(), readAnonymousLimit: anonymous, readAuthenticatedLimit: authenticated);
        var exception = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("must be between 1 and 10000", exception.Message);
    }

    /// <summary>Leaves IAM routes unavailable when IAM is not configured.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task IamRoutesAreDisabledWithoutConfiguration()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseEnvironment("Testing"));
        using var client = CreateClient(factory);
        using var response = await Send(client, null, "key", "Name");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>Matches the host's mapped HTTP routes against the expected first-release surface.</summary>
    [Fact]
    public void MappedEndpointsMatchFirstReleaseSurface()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider(), invitationKeys: new FakeInvitationKeys());
        using var client = CreateClient(factory);
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => $"{method} {endpoint.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToArray();
        var expected = sourceArray.Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, routes);
    }

    /// <summary>Keeps platform routes unmapped even when IAM is enabled and a valid bearer token is supplied.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task PlatformRoutesRemainUnmappedEvenWithIamAndAValidBearer()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity);
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        var id = Guid.NewGuid();
        foreach (var (method, path) in new[]
        {
            (HttpMethod.Get, "/v1/platform/organizations"),
            (HttpMethod.Post, $"/v1/platform/organizations/{id}/disable"),
            (HttpMethod.Post, $"/v1/platform/organizations/{id}/ownership-transfers"),
            (HttpMethod.Post, $"/v1/platform/users/{id}/unlock"),
            (HttpMethod.Get, "/v1/platform/audit-records"),
            (HttpMethod.Post, "/v1/platform/impersonations"),
            (HttpMethod.Post, $"/v1/platform/impersonations/{id}/revoke")
        })
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        Assert.Equal(0, identity.Calls);
    }

    /// <summary>Returns not found for unavailable webhook routes.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task WebhookRoutesAreUnavailable()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        using var response = await Get(client, "/v1/webhooks", Token(key, Guid.NewGuid().ToString("N")));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>Reports database outages as readiness failures while keeping liveness healthy.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DatabaseOutageFailsReadinessButNotLiveness()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider(),
            connectionString: "Server=127.0.0.1,1;Database=identity;User ID=test;Password=test;Connect Timeout=1;Encrypt=True;TrustServerCertificate=True");
        using var client = CreateClient(factory);
        using var health = await client.GetAsync("/health");
        using var alive = await client.GetAsync("/alive");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
    }

    /// <summary>Leaves API-key routes unavailable and rejects API-key credentials while accepting bearer authentication.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ApiKeyRoutesAreUnavailableAndApiKeyCredentialsAreRejected()
    {
        using var key = RSA.Create(2048);
        using var factory = CreateFactory(key, new FakeIdentityProvider());
        using var client = CreateClient(factory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var ownerResponse = await Send(client, token, "bearer-only-owner", "Owner");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        using var route = await GetTenant(client, "/v1/api-keys", "Bearer", token, owner.OrganizationId);
        using var apiKey = await GetTenant(client, $"/v1/organizations/{owner.OrganizationId:D}", "ApiKey", "prefix.secret", owner.OrganizationId);
        using var bearer = await GetTenant(client, $"/v1/organizations/{owner.OrganizationId:D}", "Bearer", token, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.NotFound, route.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, apiKey.StatusCode);
        Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);
    }

    /// <summary>Fails host startup when required tenant MFA configuration is missing.</summary>
    /// <param name="setting">The required MFA setting omitted from host configuration.</param>
    [Theory]
    [InlineData("Iam:TenantMfaClaimNamespace")]
    [InlineData("Iam:TenantMfaAllowedClients:0")]
    public void MissingTenantMfaConfigurationFailsStartup(string setting)
    {
        using var key = RSA.Create(2048);
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider());
        using var factory = baseFactory.WithWebHostBuilder(builder => builder.UseSetting(setting, ""));
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    /// <summary>Requires verified MFA for tenant administration while allowing ordinary member reads without MFA.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task TenantAdministrationRequiresVerifiedMfaWithoutBlockingOrdinaryMemberReads()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider();
        using var factory = CreateFactory(key, identity, invitationKeys: new FakeInvitationKeys());
        using var client = CreateClient(factory);
        var ownerSubject = Guid.NewGuid().ToString("N");
        var ownerWithoutMfa = Token(key, ownerSubject, includeMfa: false);
        using var rejectedOnboarding = await Send(client, ownerWithoutMfa, "mfa-owner", "Owner");
        Assert.Equal(HttpStatusCode.Forbidden, rejectedOnboarding.StatusCode);
        Assert.Contains("mfa-required", await rejectedOnboarding.Content.ReadAsStringAsync());
        Assert.Equal(0, identity.Calls);
        var ownerToken = Token(key, ownerSubject);
        using var ownerResponse = await Send(client, ownerToken, "mfa-owner", "Owner");
        var owner = (await ownerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var managerSubject = Guid.NewGuid().ToString("N");
        var managerToken = Token(key, managerSubject);
        using var managerResponse = await Send(client, managerToken, "mfa-manager", "Manager");
        var manager = (await managerResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        var adminSubject = Guid.NewGuid().ToString("N");
        var adminToken = Token(key, adminSubject);
        using var adminResponse = await Send(client, adminToken, "mfa-admin", "Admin");
        var admin = (await adminResponse.Content.ReadFromJsonAsync<CreateOrganizationResponse>())!;
        await using var db = CreateContext();
        db.Memberships.AddRange(
            new Membership { Id = Guid.NewGuid(), OrganizationId = owner.OrganizationId, UserId = manager.UserId, RoleCode = RoleCodes.Member, IsActive = true },
            new Membership { Id = Guid.NewGuid(), OrganizationId = owner.OrganizationId, UserId = admin.UserId, RoleCode = RoleCodes.Admin, IsActive = true });
        await db.SaveChangesAsync();

        var organizationPath = $"/v1/organizations/{owner.OrganizationId:D}";
        foreach (var invalid in new[]
        {
            ownerWithoutMfa,
            Token(key, ownerSubject, mfaAt: DateTimeOffset.UtcNow.AddHours(-13)),
            Token(key, ownerSubject, mfaAt: DateTimeOffset.UtcNow.AddHours(1)),
            Token(key, ownerSubject, factor: "email"),
            Token(key, ownerSubject, clientId: "untrusted-client"),
            Token(key, ownerSubject, extraClaims: [new Claim(MfaNamespace + "mfa_factor", "otp")])
        })
        {
            using var rejected = await GetTenant(client, organizationPath, "Bearer", invalid, owner.OrganizationId);
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
            Assert.Contains("mfa-required", await rejected.Content.ReadAsStringAsync());
        }
        using var adminDenied = await GetTenant(client, organizationPath, "Bearer", Token(key, adminSubject, includeMfa: false), owner.OrganizationId);
        using var adminAllowed = await GetTenant(client, organizationPath, "Bearer", adminToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.Forbidden, adminDenied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, adminAllowed.StatusCode);
        var managerWithoutMfa = Token(key, managerSubject, includeMfa: false);
        using var ordinaryRead = await GetTenant(client, organizationPath, "Bearer", managerWithoutMfa, owner.OrganizationId);
        using var delegatedDenied = await GetTenant(client, "/v1/invitations", "Bearer", managerWithoutMfa, owner.OrganizationId);
        using var delegatedAllowed = await GetTenant(client, "/v1/invitations", "Bearer", adminToken, owner.OrganizationId);
        Assert.Equal(HttpStatusCode.OK, ordinaryRead.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delegatedDenied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, delegatedAllowed.StatusCode);
        using var additional = await Mutate(client, HttpMethod.Post, "/v1/organizations", ownerWithoutMfa, null, null,
            new Identity.Contracts.V1.Organizations.CreateOrganizationRequest("No MFA"), "mfa-org");
        Assert.Equal(HttpStatusCode.Forbidden, additional.StatusCode);
        Assert.False(await db.Organizations.AnyAsync(x => x.Name == "No MFA"));
    }

}
