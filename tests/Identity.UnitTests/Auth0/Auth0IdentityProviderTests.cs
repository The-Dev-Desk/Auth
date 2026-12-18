using System.Net;
using System.Text;
using System.Text.Json;
using Identity.Application.Features.Invitations.Prepare;
using Identity.Application.Identity;
using Identity.Auth0;
using Xunit;

namespace Identity.UnitTests.Auth0;

/// <summary>Verifies Auth0 management-token use and identity profile retrieval.</summary>
public sealed class Auth0IdentityProviderTests
{
    private const string Issuer = "https://identity.example.invalid/";

    /// <summary>Reads and updates only the dedicated user metadata field for the authenticated subject.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DisplayNameUsesOnlyDedicatedMetadataAndTrustedSubject()
    {
        var handler = new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""");
            Assert.Equal("/api/v2/users/auth0%7Csubject", request.RequestUri.AbsolutePath);
            Assert.True(request.Options.TryGetValue(Auth0IdentityProvider.SensitiveRequestKey, out var sensitive) && sensitive);
            if (request.Method == HttpMethod.Get)
            {
                Assert.Equal("?fields=user_id,user_metadata&include_fields=true", request.RequestUri.Query);
                return Json(HttpStatusCode.OK, """{"user_id":"auth0|subject","user_metadata":{"identity_display_name":"Initial","other":"retained"}}""");
            }
            Assert.Equal(HttpMethod.Patch, request.Method);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Single(body.RootElement.EnumerateObject());
            var metadata = body.RootElement.GetProperty("user_metadata");
            Assert.Single(metadata.EnumerateObject());
            Assert.Equal("Updated", metadata.GetProperty("identity_display_name").GetString());
            return Json(HttpStatusCode.OK, """{"user_id":"auth0|subject","user_metadata":{"identity_display_name":"Updated","other":"retained"}}""");
        });
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);
        Assert.Equal("Initial", await provider.GetDisplayNameAsync(Issuer, "auth0|subject", CancellationToken.None));
        await provider.SetDisplayNameAsync(Issuer, "auth0|subject", "Updated", CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetDisplayNameAsync(Issuer, "../other", CancellationToken.None));
    }

    /// <summary>Preserves the distinction between an unset display name and an invalid provider response.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DisplayNameReadAllowsMissingMetadata()
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.OK, """{"user_id":"auth0|subject"}""")));
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);
        Assert.Null(await provider.GetDisplayNameAsync(Issuer, "auth0|subject", CancellationToken.None));
    }

    /// <summary>Surfaces provider failures and unconfirmed writes without exposing provider response details.</summary>
    /// <param name="status">The simulated provider response status.</param>
    /// <param name="body">The simulated provider response body.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "private provider detail")]
    [InlineData(HttpStatusCode.OK, """{"user_id":"different","user_metadata":{"identity_display_name":"Updated"}}""")]
    [InlineData(HttpStatusCode.OK, """{"user_id":"auth0|subject","user_metadata":{"identity_display_name":"Other"}}""")]
    public async Task DisplayNameUpdateRequiresProviderConfirmation(HttpStatusCode status, string body)
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""")
            : Json(status, body)));
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);
        var error = await Assert.ThrowsAsync<IdentityProviderUnavailableException>(
            () => provider.SetDisplayNameAsync(Issuer, "auth0|subject", "Updated", CancellationToken.None));
        Assert.DoesNotContain("private", error.Message);
    }

    /// <summary>Checks that account detection is scoped to the configured connection.</summary>
    /// <param name="users">The provider's users-by-email response JSON.</param>
    /// <param name="expected">The expected invitation account status.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("[]", InvitationAccountStatus.New)]
    [InlineData("""[{"email":"member@example.test","identities":[{"connection":"other"}]}]""", InvitationAccountStatus.New)]
    [InlineData("""[{"email":"member@example.test","identities":[{"connection":"invited"}]}]""", InvitationAccountStatus.Existing)]
    [InlineData("""[{"email":"member@example.test","identities":[{"connection":"invited"}]},{"email":"member@example.test","identities":[{"connection":"invited"}]}]""", InvitationAccountStatus.Unknown)]
    public async Task InvitationAccountLookupUsesConfiguredConnection(string users, InvitationAccountStatus expected)
    {
        var handler = new Handler(request =>
        {
            Assert.True(request.Options.TryGetValue(Auth0IdentityProvider.SensitiveRequestKey, out var sensitive) && sensitive);
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Task.FromResult(Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}"""));
            Assert.Equal("/api/v2/users-by-email", request.RequestUri.AbsolutePath);
            Assert.Equal("?email=member%40example.test&fields=email,identities&include_fields=true", request.RequestUri.Query);
            return Task.FromResult(Json(HttpStatusCode.OK, users));
        });
        using var provider = new Auth0IdentityProvider(
            new Auth0Settings(Issuer, "client", "test-secret", invitationConnection: "invited"), handler);

        Assert.Equal(expected, await provider.FindAsync("Member@example.test", CancellationToken.None));
    }

    /// <summary>Checks that malformed responses fail instead of treating an account as new.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task InvitationAccountLookupRejectsMalformedResults()
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.OK, """[{"identities":null}]""")));
        using var provider = new Auth0IdentityProvider(
            new Auth0Settings(Issuer, "client", "test-secret", invitationConnection: "invited"), handler);

        await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() => provider.FindAsync("member@example.test", CancellationToken.None));
    }

    /// <summary>Checks ticket creation uses the authenticated subject and configured return URL.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task VerificationTicketUsesTrustedIdentityAndReturnUrl()
    {
        var handler = new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""");
            Assert.Equal("/api/v2/tickets/email-verification", request.RequestUri.AbsolutePath);
            Assert.True(request.Options.TryGetValue(Auth0IdentityProvider.SensitiveRequestKey, out var sensitive) && sensitive);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("auth0|subject", body.RootElement.GetProperty("user_id").GetString());
            Assert.Equal("https://app.example.invalid/email-verification?handoff=marker", body.RootElement.GetProperty("result_url").GetString());
            Assert.Equal(3600, body.RootElement.GetProperty("ttl_sec").GetInt32());
            Assert.Equal(3, body.RootElement.EnumerateObject().Count());
            return Json(HttpStatusCode.Created, """{"ticket":"https://identity.example.invalid/lo/verify_email?ticket=example"}""");
        });
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);

        var ticket = await provider.CreateVerificationTicketAsync(Issuer, "auth0|subject",
            new Uri("https://app.example.invalid/email-verification?handoff=marker"), 3600, CancellationToken.None);

        Assert.Equal("https://identity.example.invalid/lo/verify_email?ticket=example", ticket.AbsoluteUri);
    }

    /// <summary>Checks that malformed or untrusted ticket URLs fail closed.</summary>
    /// <param name="response">The malformed or untrusted provider response.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("""{"ticket":"https://attacker.example.invalid/verify"}""")]
    [InlineData("""{"ticket":"http://identity.example.invalid/verify"}""")]
    [InlineData("""{"ticket":"https://user@identity.example.invalid/verify"}""")]
    [InlineData("""{"ticket":null}""")]
    [InlineData("invalid-json")]
    public async Task VerificationTicketRejectsInvalidProviderResponses(string response)
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.Created, response)));
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);

        await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() => provider.CreateVerificationTicketAsync(
            Issuer, "auth0|subject", new Uri("https://app.example.invalid/verification"), 3600, CancellationToken.None));
    }

    /// <summary>Checks invalid ticket inputs do not reach the provider.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task VerificationTicketRejectsInvalidInputs()
    {
        var handler = new Handler(_ => throw new InvalidOperationException("Unexpected request"));
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);
        var resultUrl = new Uri("https://app.example.invalid/verification");
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.CreateVerificationTicketAsync(
            Issuer, "../subject", resultUrl, 3600, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => provider.CreateVerificationTicketAsync(
            Issuer, "subject", new Uri("http://app.example.invalid/verification"), 3600, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => provider.CreateVerificationTicketAsync(
            Issuer, "subject", resultUrl, 599, CancellationToken.None));
        Assert.Equal(0, handler.Calls);
    }

    /// <summary>Allows a canonical ticket host when requests use a custom domain.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task VerificationTicketAllowsCanonicalManagementHost()
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.Created, """{"ticket":"https://tenant.example.invalid/lo/verify_email?ticket=example"}""")));
        using var provider = new Auth0IdentityProvider(
            new Auth0Settings(Issuer, "client", "test-secret", "https://tenant.example.invalid/"), handler);

        var ticket = await provider.CreateVerificationTicketAsync(
            Issuer, "subject", new Uri("https://app.example.invalid/verification"), 3600, CancellationToken.None);

        Assert.Equal("tenant.example.invalid", ticket.Host);
    }

    /// <summary>Checks ticket provider failures do not expose response details.</summary>
    /// <param name="status">The simulated provider response status.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task VerificationTicketSanitizesProviderFailures(HttpStatusCode status)
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""")
            : Json(status, "private provider detail")));
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);

        var error = await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() => provider.CreateVerificationTicketAsync(
            Issuer, "subject", new Uri("https://app.example.invalid/verification"), 3600, CancellationToken.None));

        Assert.DoesNotContain("private provider detail", error.Message);
    }

    /// <summary>Checks token reuse and invalidation after an unauthorized profile response.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReusesManagementTokenAndInvalidatesItAfterUnauthorizedResponse()
    {
        var tokenCalls = 0;
        var profileCalls = 0;
        var handler = new Handler(request =>
        {
            if (request.Method == HttpMethod.Post)
                return Task.FromResult(Json(HttpStatusCode.OK, $"{{\"access_token\":\"token-{++tokenCalls}\",\"token_type\":\"Bearer\",\"expires_in\":3600}}"));

            profileCalls++;
            Assert.Equal(profileCalls < 3 ? "token-1" : "token-2", request.Headers.Authorization!.Parameter);
            return Task.FromResult(profileCalls == 2 ? Json(HttpStatusCode.Unauthorized, "private") :
                Json(HttpStatusCode.OK, """{"user_id":"subject","email":"user@example.invalid","email_verified":true}"""));
        });
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);
        await provider.GetProfileAsync(Issuer, "subject", CancellationToken.None);
        await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() => provider.GetProfileAsync(Issuer, "subject", CancellationToken.None));
        await provider.GetProfileAsync(Issuer, "subject", CancellationToken.None);
        Assert.Equal(2, tokenCalls);
        Assert.Equal(3, profileCalls);
    }

    /// <summary>Checks management credentials, protected requests, and verified profile mapping.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task FetchesManagementTokenAndVerifiedProfileWithoutFollowingClientClaims()
    {
        var handler = new Handler(async request =>
        {
            Assert.True(request.Options.TryGetValue(Auth0IdentityProvider.SensitiveRequestKey, out var sensitive) && sensitive);
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                Assert.Equal("client_credentials", body.RootElement.GetProperty("grant_type").GetString());
                Assert.Equal(Issuer + "api/v2/", body.RootElement.GetProperty("audience").GetString());
                return Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""");
            }

            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/api/v2/users/auth0%7Csubject", request.RequestUri.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("test-token", request.Headers.Authorization.Parameter);
            return Json(HttpStatusCode.OK, """{"user_id":"auth0|subject","email":"user@example.invalid","email_verified":true,"name":"Example"}""");
        });
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);
        var profile = await provider.GetProfileAsync(Issuer, "auth0|subject", CancellationToken.None);

        Assert.Equal(new IdentityProfile(Issuer, "auth0|subject", "user@example.invalid", true, "Example"), profile);
        Assert.Equal(2, handler.Calls);
    }

    /// <summary>Uses the provider connection only when the identity is unambiguously unlinked.</summary>
    /// <param name="identities">The provider's identities JSON.</param>
    /// <param name="expected">The expected connection name, if unambiguous.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("""[{"connection":"customer-connection"}]""", "customer-connection")]
    [InlineData("""[{"connection":"database"},{"connection":"customer-connection"}]""", null)]
    [InlineData("""[{"connection":""}]""", null)]
    [InlineData("[]", null)]
    public async Task ProfileConnectionIsUnavailableForLinkedOrInvalidIdentities(string identities, string? expected)
    {
        var handler = new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
            ? Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.OK, $$"""{"user_id":"auth0|subject","email":"user@example.invalid","email_verified":true,"identities":{{identities}}}""")));
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);

        var profile = await provider.GetProfileAsync(Issuer, "auth0|subject", CancellationToken.None);
        Assert.Equal(expected, profile.Connection);
    }

    /// <summary>Uses the canonical tenant audience while calling both endpoints through the custom issuer.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task CustomDomainUsesCanonicalManagementAudience()
    {
        const string tenantIssuer = "https://tenant.example.invalid/";
        var handler = new Handler(async request =>
        {
            Assert.Equal("identity.example.invalid", request.RequestUri!.Host);
            if (request.RequestUri.AbsolutePath == "/oauth/token")
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                Assert.Equal(tenantIssuer + "api/v2/", body.RootElement.GetProperty("audience").GetString());
                return Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""");
            }

            Assert.Equal("/api/v2/users/subject", request.RequestUri.AbsolutePath);
            return Json(HttpStatusCode.OK, """{"user_id":"subject","email":"user@example.invalid","email_verified":true}""");
        });
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret", tenantIssuer), handler);

        var profile = await provider.GetProfileAsync(Issuer, "subject", CancellationToken.None);
        Assert.True(profile.EmailVerified);
        Assert.Equal(2, handler.Calls);
    }

    /// <summary>Checks missing verification defaults to false and display name falls back to email.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task MissingVerificationFailsClosedAndNameFallbackIsExplicit()
    {
        var handler = new Handler(request => Task.FromResult(request.Method == HttpMethod.Post
            ? Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.OK, """{"user_id":"subject","email":"user@example.invalid"}""")));
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);

        var profile = await provider.GetProfileAsync(Issuer, "subject", CancellationToken.None);
        Assert.False(profile.EmailVerified);
        Assert.Equal("user@example.invalid", profile.DisplayName);
    }

    /// <summary>Checks mismatched identities are rejected without exposing provider details.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsUnexpectedIdentityAndDoesNotExposeProviderResponse()
    {
        var handler = new Handler(request => Task.FromResult(request.Method == HttpMethod.Post
            ? Json(HttpStatusCode.OK, """{"access_token":"test-token","token_type":"Bearer"}""")
            : Json(HttpStatusCode.OK, """{"user_id":"other","email":"private@example.invalid","email_verified":true}""")));
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);

        var error = await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() => provider.GetProfileAsync(Issuer, "subject", CancellationToken.None));
        Assert.DoesNotContain("private@example.invalid", error.Message);
        Assert.DoesNotContain("test-secret", error.Message);
    }

    /// <summary>Checks issuer and subject validation and sanitized provider errors.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsIssuerMismatchUnsafeSubjectAndProviderFailures()
    {
        var handler = new Handler(_ => Task.FromResult(Json(HttpStatusCode.ServiceUnavailable, "secret provider details")));
        using var provider = new Auth0IdentityProvider(new Auth0Settings(Issuer, "client", "test-secret"), handler);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetProfileAsync("https://other.example.invalid/", "subject", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetProfileAsync(Issuer, "../admin", CancellationToken.None));
        Assert.Equal(0, handler.Calls);

        var error = await Assert.ThrowsAsync<IdentityProviderUnavailableException>(() => provider.GetProfileAsync(Issuer, "subject", CancellationToken.None));
        Assert.Contains("503", error.Message);
        Assert.DoesNotContain("secret provider details", error.Message);
    }

    /// <summary>Checks unsafe issuers are rejected and settings formatting hides secrets.</summary>
    [Fact]
    public void SettingsRejectUnsafeIssuerAndDoNotFormatTheSecret()
    {
        Assert.Throws<ArgumentException>(() => new Auth0Settings("http://identity.example.invalid/", "client", "test-secret"));
        Assert.Throws<ArgumentException>(() => new Auth0Settings("https://identity.example.invalid/path", "client", "test-secret"));
        Assert.DoesNotContain("test-secret", new Auth0Settings(Issuer, "client", "test-secret").ToString());
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string content) => new(status)
    {
        Content = new StringContent(content, Encoding.UTF8, "application/json")
    };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        /// <summary>Gets the number of HTTP requests handled.</summary>
        public int Calls { get; private set; }
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request);
        }
    }
}
