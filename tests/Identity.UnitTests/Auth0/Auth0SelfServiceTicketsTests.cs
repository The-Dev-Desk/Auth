using System.Net;
using System.Text;
using System.Text.Json;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Organizations.Sso;
using Identity.Application.Identity;
using Identity.Auth0;
using Xunit;

namespace Identity.UnitTests.Auth0;

/// <summary>Verifies self-service setup ticket requests and response validation.</summary>
public sealed class Auth0SelfServiceTicketsTests
{
    private const string Issuer = "https://identity.example.invalid/";

    /// <summary>Checks the ticket's client, domain verification, and lifetime.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CreatesShortLivedTicketForOnlyTheSpecifiedClient()
    {
        var operationId = Guid.NewGuid();
        var handler = new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}""");
            Assert.Equal("/api/v2/self-service-profiles/ssp_test/sso-ticket", request.RequestUri.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal(operationId.ToString("N"), Assert.Single(request.Headers.GetValues("X-Correlation-ID")));
            Assert.True(request.Options.TryGetValue(Auth0IdentityProvider.SensitiveRequestKey, out var sensitive) && sensitive);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var root = body.RootElement;
            Assert.Equal("identity-abc", root.GetProperty("connection_config").GetProperty("name").GetString());
            Assert.False(root.GetProperty("connection_config").GetProperty("is_domain_connection").GetBoolean());
            Assert.False(root.GetProperty("connection_config").GetProperty("show_as_button").GetBoolean());
            Assert.Equal("browser123", Assert.Single(root.GetProperty("enabled_clients").EnumerateArray()).GetString());
            Assert.Equal(900, root.GetProperty("ttl_sec").GetInt32());
            Assert.Equal("required", root.GetProperty("domain_aliases_config").GetProperty("domain_verification").GetString());
            Assert.False(root.GetProperty("use_for_organization_discovery").GetBoolean());
            Assert.False(root.TryGetProperty("enabled_organizations", out _));
            Assert.False(root.TryGetProperty("provisioning_config", out _));
            return Json(HttpStatusCode.Created, """{"ticket":"https://identity.example.invalid/self-service/connections-flow?ticket=example"}""");
        });
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);

        var ticket = await provider.CreateAsync("ssp_test", "identity-abc", "browser123", operationId, CancellationToken.None);

        Assert.Equal("https://identity.example.invalid/self-service/connections-flow?ticket=example", ticket.AbsoluteUri);
    }

    /// <summary>A follow-up ticket can resume verification without provisioning or unrelated clients.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CreatesFollowUpTicketForExistingConnection()
    {
        var operationId = Guid.NewGuid();
        var handler = new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}""");
            Assert.Equal(operationId.ToString("N"), Assert.Single(request.Headers.GetValues("X-Correlation-ID")));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var root = body.RootElement;
            Assert.Equal("con_customer", root.GetProperty("connection_id").GetString());
            Assert.False(root.TryGetProperty("connection_config", out _));
            Assert.False(root.TryGetProperty("enabled_clients", out _));
            Assert.Equal("required", root.GetProperty("domain_aliases_config").GetProperty("domain_verification").GetString());
            Assert.False(root.GetProperty("enabled_features").GetProperty("provisioning").GetBoolean());
            Assert.Equal(900, root.GetProperty("ttl_sec").GetInt32());
            return Json(HttpStatusCode.Created, """{"ticket":"https://identity.example.invalid/self-service/connections-flow?ticket=example"}""");
        });
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);
        var ticket = await provider.CreateForExistingAsync("ssp_test", "con_customer", operationId, CancellationToken.None);
        Assert.Equal("identity.example.invalid", ticket.Host);
        await Assert.ThrowsAsync<ArgumentException>(() => provider.CreateForExistingAsync("ssp_test", "../bad", operationId, CancellationToken.None));
    }

    /// <summary>Finds only the exact reserved OIDC connection.</summary>
    /// <param name="response">The provider's connection discovery JSON.</param>
    /// <param name="expected">The expected connection identifier, if found.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("[]", null)]
    [InlineData("""[{"id":"con_customer","name":"identity-customer","strategy":"oidc"}]""", "con_customer")]
    public async Task FindsReservedConnection(string response, string? expected)
    {
        var handler = new Handler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Task.FromResult(Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}"""));
            Assert.Equal("/api/v2/connections", request.RequestUri.AbsolutePath);
            Assert.Contains("name=identity-customer", request.RequestUri.Query);
            return Task.FromResult(Json(HttpStatusCode.OK, response));
        });
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);
        Assert.Equal(expected, await provider.FindConnectionIdAsync("identity-customer", CancellationToken.None));
    }

    /// <summary>Rejects unexpected, duplicate, or unrelated provider connections.</summary>
    /// <param name="response">The invalid connection discovery response.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("""[{"id":"con_customer","name":"other","strategy":"oidc"}]""")]
    [InlineData("""[{"id":"con_customer","name":"identity-customer","strategy":"auth0"}]""")]
    [InlineData("""[{"id":"../bad","name":"identity-customer","strategy":"oidc"}]""")]
    [InlineData("""[{},{}]""")]
    public async Task RejectsInvalidConnectionDiscovery(string response)
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.OK, response)));
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);
        await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() =>
            provider.FindConnectionIdAsync("identity-customer", CancellationToken.None));
    }

    /// <summary>Checks that untrusted or malformed ticket URLs are rejected.</summary>
    /// <param name="response">The invalid ticket response.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("""{"ticket":"https://attacker.example.invalid/setup"}""")]
    [InlineData("""{"ticket":"http://identity.example.invalid/setup"}""")]
    [InlineData("""{"ticket":"https://user@identity.example.invalid/setup"}""")]
    [InlineData("""{"ticket":"https://identity.example.invalid/setup?ticket=example"}""")]
    [InlineData("""{"ticket":"https://identity.example.invalid/self-service/connections-flow"}""")]
    [InlineData("""{"ticket":"https://identity.example.invalid/self-service/connections-flow?ticket=a&ticket=b"}""")]
    [InlineData("""{"ticket":"https://identity.example.invalid/self-service/connections-flow?ticket=.."}""")]
    [InlineData("""{"ticket":"https://identity.example.invalid/self-service/connections-flow?ticket=a%2Fb"}""")]
    [InlineData("""{"ticket":null}""")]
    [InlineData("invalid-json")]
    public async Task RejectsInvalidTicketResponses(string response)
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.Created, response)));
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);

        await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() =>
            provider.CreateAsync("ssp_test", "identity-abc", "browser123", Guid.NewGuid(), CancellationToken.None));
    }

    /// <summary>Requests revocation without exposing the ticket identifier in diagnostics.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RevokesTicketUsingItsUrlIdentifier()
    {
        var handler = new Handler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Task.FromResult(Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}"""));
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/v2/self-service-profiles/ssp_test/sso-ticket/ticket-id/revoke", request.RequestUri.AbsolutePath);
            Assert.True(request.Options.TryGetValue(Auth0IdentityProvider.SensitiveRequestKey, out var sensitive) && sensitive);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        });
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);
        await provider.RevokeAsync("ssp_test",
            new Uri("https://identity.example.invalid/self-service/connections-flow?ticket=ticket-id"), CancellationToken.None);
    }

    /// <summary>Revocation is acknowledged only by the documented asynchronous response.</summary>
    /// <param name="status">The simulated revocation response status.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task RejectsUnacknowledgedRevocation(HttpStatusCode status)
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}""")
            : Json(status, "private provider detail")));
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);
        var error = await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() => provider.RevokeAsync("ssp_test",
            new Uri("https://identity.example.invalid/self-service/connections-flow?ticket=ticket-id"), CancellationToken.None));
        Assert.DoesNotContain("private provider detail", error.Message);
        Assert.DoesNotContain("ticket-id", error.Message);
    }

    /// <summary>Never sends a ticket identifier from an untrusted URL to the provider.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsRevocationOfUntrustedTicket()
    {
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"),
            new Handler(_ => throw new InvalidOperationException("Unexpected request")));
        await Assert.ThrowsAsync<ArgumentException>(() => provider.RevokeAsync("ssp_test",
            new Uri("https://attacker.example.invalid/self-service/connections-flow?ticket=secret"), CancellationToken.None));
    }

    /// <summary>Checks that provider errors retain the status but not private details.</summary>
    /// <param name="status">The simulated provider response status.</param>
    /// <param name="failure">The expected sanitized failure category.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, SsoProviderFailure.Rejected)]
    [InlineData(HttpStatusCode.Forbidden, SsoProviderFailure.Rejected)]
    [InlineData(HttpStatusCode.Conflict, SsoProviderFailure.Conflict)]
    [InlineData(HttpStatusCode.TooManyRequests, SsoProviderFailure.RateLimited)]
    public async Task ReportsProviderStatusWithoutLeakingResponse(HttpStatusCode status, SsoProviderFailure failure)
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}""")
            : Json(status, "private provider detail")));
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);

        var error = await Assert.ThrowsAsync<SsoProviderException>(() =>
            provider.CreateAsync("ssp_test", "identity-abc", "browser123", Guid.NewGuid(), CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.DoesNotContain("private provider detail", error.Message);
    }

    /// <summary>Checks invalid identifiers are rejected before making a request.</summary>
    /// <param name="profile">The self-service profile identifier under test.</param>
    /// <param name="connection">The identity provider connection.</param>
    /// <param name="client">The client identifier under test.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("../bad", "identity-abc", "browser123")]
    [InlineData("ssp_test", "bad--name", "browser123")]
    [InlineData("ssp_test", "identity-abc", "bad/client")]
    public async Task RejectsInvalidInputsBeforeCallingAuth0(string profile, string connection, string client)
    {
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"),
            new Handler(_ => throw new InvalidOperationException("Unexpected request")));

        await Assert.ThrowsAsync<ArgumentException>(() => provider.CreateAsync(profile, connection, client, Guid.NewGuid(), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => provider.CreateAsync("ssp_test", "identity-abc", "browser123", Guid.Empty, CancellationToken.None));
    }

    /// <summary>Accepts only exact domains returned for the bound OIDC connection.</summary>
    /// <param name="email">The email address.</param>
    /// <param name="allowed">Whether the email domain should be allowed.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("user@example.test", true)]
    [InlineData("user@EXAMPLE.TEST", true)]
    [InlineData("user@sub.example.test", false)]
    [InlineData("user@example.test.attacker.test", false)]
    [InlineData("user@other.test", false)]
    public async Task ChecksCurrentConnectionDomains(string email, bool allowed)
    {
        var handler = new Handler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Task.FromResult(Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}"""));
            Assert.Equal("/api/v2/connections/con_customer", request.RequestUri.AbsolutePath);
            Assert.True(request.Options.TryGetValue(Auth0IdentityProvider.SensitiveRequestKey, out var sensitive) && sensitive);
            return Task.FromResult(Json(HttpStatusCode.OK,
                """{"id":"con_customer","name":"customer","strategy":"oidc","options":{"domain_aliases":["example.test"]}}"""));
        });
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);
        Assert.Equal(allowed, await provider.IsEmailDomainAllowedAsync(new("con_customer", "customer"), email, CancellationToken.None));
    }

    /// <summary>Fails closed when provider connection metadata is inconsistent or unavailable.</summary>
    /// <param name="response">The inconsistent provider connection metadata.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("""{"id":"con_other","name":"customer","strategy":"oidc","options":{"domain_aliases":["example.test"]}}""")]
    [InlineData("""{"id":"con_customer","name":"other","strategy":"oidc","options":{"domain_aliases":["example.test"]}}""")]
    [InlineData("""{"id":"con_customer","name":"customer","strategy":"auth0","options":{"domain_aliases":["example.test"]}}""")]
    [InlineData("""{"id":"con_customer","name":"customer","strategy":"oidc"}""")]
    public async Task RejectsUntrustedConnectionMetadata(string response)
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.OK, response)));
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);
        await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() =>
            provider.IsEmailDomainAllowedAsync(new("con_customer", "customer"), "user@example.test", CancellationToken.None));
    }

    /// <summary>A removed provider domain is no longer accepted on the next request.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RechecksDomainsInsteadOfCachingRevokedAliases()
    {
        var calls = 0;
        var handler = new Handler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Task.FromResult(Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}"""));
            var domains = ++calls == 1 ? new[] { "example.test" } : [];
            return Task.FromResult(Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
            {
                id = "con_customer",
                name = "customer",
                strategy = "oidc",
                options = new { domain_aliases = domains }
            })));
        });
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);
        var connection = new InvitationConnection("con_customer", "customer");
        Assert.True(await provider.IsEmailDomainAllowedAsync(connection, "user@example.test", CancellationToken.None));
        Assert.False(await provider.IsEmailDomainAllowedAsync(connection, "user@example.test", CancellationToken.None));
    }

    /// <summary>Activation requires verified domains and only the configured client.</summary>
    /// <param name="aliases">The provider's domain aliases JSON.</param>
    /// <param name="clients">The provider's enabled clients JSON.</param>
    /// <param name="expected">Whether the connection should be ready.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("""["example.test"]""", """{"clients":[{"client_id":"browser123"}]}""", true)]
    [InlineData("[]", """{"clients":[{"client_id":"browser123"}]}""", false)]
    [InlineData("""["*.example.test"]""", """{"clients":[{"client_id":"browser123"}]}""", false)]
    [InlineData("""["example.test"]""", """{"clients":[]}""", false)]
    [InlineData("""["example.test"]""", """{"clients":[{"client_id":"other"}]}""", false)]
    [InlineData("""["example.test"]""", """{"clients":[{"client_id":"browser123"},{"client_id":"other"}]}""", false)]
    [InlineData("""["example.test"]""", """{"clients":[{"client_id":"browser123"}],"next":"more"}""", false)]
    public async Task ReadinessRequiresDomainsAndTheExpectedClient(string aliases, string clients, bool expected)
    {
        var handler = new Handler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Task.FromResult(Json(HttpStatusCode.OK, """{"access_token":"token","token_type":"Bearer"}"""));
            if (request.RequestUri.AbsolutePath.EndsWith("/clients", StringComparison.Ordinal))
                return Task.FromResult(Json(HttpStatusCode.OK, clients));
            var response = """{"id":"con_customer","name":"customer","strategy":"oidc","options":{"domain_aliases":""" + aliases + "}}";
            return Task.FromResult(Json(HttpStatusCode.OK, response));
        });
        using var provider = new Auth0SelfServiceTickets(new Auth0Settings(Issuer, "client", "secret"), handler);
        Assert.Equal(expected, await provider.IsReadyAsync(new("con_customer", "customer"), "browser123", CancellationToken.None));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
