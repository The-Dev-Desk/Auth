using System.Net;
using System.Text;
using Identity.Application.Identity;
using Identity.Auth0;
using Xunit;

namespace Identity.UnitTests.Auth0;

/// <summary>Verifies Auth0 identity deletion without contacting the provider.</summary>
public sealed class Auth0IdentityDeletionTests
{
    private const string Issuer = "https://identity.example.invalid/";

    /// <summary>Checks deletion targets only the encoded subject and accepts an already missing user.</summary>
    /// <param name="status">The simulated deletion response status.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task DeletesSpecifiedIdentityOrAcceptsMissingUser(HttpStatusCode status)
    {
        var handler = new Handler((request, _) =>
        {
            Assert.True(request.Options.TryGetValue(Auth0IdentityProvider.SensitiveRequestKey, out var sensitive) && sensitive);
            if (request.RequestUri!.AbsolutePath == "/oauth/token")
                return Task.FromResult(Token("token"));

            Assert.Equal(HttpMethod.Delete, request.Method);
            Assert.Equal("/api/v2/users/auth0%7Cname%3F%23%25", request.RequestUri.AbsolutePath);
            Assert.Empty(request.RequestUri.Query);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("token", request.Headers.Authorization.Parameter);
            Assert.Null(request.Content);
            return Task.FromResult(new HttpResponseMessage(status));
        });
        using var provider = CreateProvider(handler);
        IIdentityDeletionProvider deletion = provider;
        await deletion.DeleteIdentityAsync(Issuer, "auth0|name?#%", CancellationToken.None);
        Assert.Equal(2, handler.Calls);
    }

    /// <summary>Checks untrusted identifiers are rejected before any outgoing request.</summary>
    /// <param name="issuer">The identity provider issuer.</param>
    /// <param name="subject">The provider-issued subject.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("https://other.example.invalid/", "subject")]
    [InlineData("https://identity.example.invalid", "subject")]
    [InlineData(null, "subject")]
    [InlineData(Issuer, null)]
    [InlineData(Issuer, " ")]
    [InlineData(Issuer, ".")]
    [InlineData(Issuer, "..")]
    [InlineData(Issuer, "../admin")]
    [InlineData(Issuer, "subject\\other")]
    [InlineData(Issuer, "subject\nother")]
    public async Task RejectsInvalidIdentityWithoutRequests(string? issuer, string? subject)
    {
        var handler = new Handler((_, _) => throw new InvalidOperationException("Unexpected request"));
        using var provider = CreateProvider(handler);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.DeleteIdentityAsync(issuer!, subject!, CancellationToken.None));
        Assert.Equal(0, handler.Calls);
    }

    /// <summary>Checks provider failures are sanitized and unexpected successful statuses do not imply deletion.</summary>
    /// <param name="status">The simulated deletion response status.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Accepted)]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task SurfacesProviderFailures(HttpStatusCode status)
    {
        var handler = new Handler((request, _) => Task.FromResult(request.Method == HttpMethod.Post
            ? Token("token")
            : new HttpResponseMessage(status) { Content = new StringContent("private provider details") }));
        using var provider = CreateProvider(handler);
        var error = await Assert.ThrowsAsync<IdentityProviderUnavailableException>(
            () => provider.DeleteIdentityAsync(Issuer, "subject", CancellationToken.None));
        Assert.DoesNotContain("private", error.Message);
        if ((int)status >= 400)
            Assert.Contains(((int)status).ToString(), error.Message);
    }

    /// <summary>Checks token failures cannot be mistaken for an already deleted user.</summary>
    /// <param name="status">The simulated management token response status.</param>
    /// <param name="content">The token response body.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(HttpStatusCode.NotFound, "private provider details")]
    [InlineData(HttpStatusCode.OK, "invalid json")]
    public async Task TokenFailuresDoNotImplyDeletion(HttpStatusCode status, string content)
    {
        var handler = new Handler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json")
        }));
        using var provider = CreateProvider(handler);
        var error = await Assert.ThrowsAsync<IdentityProviderUnavailableException>(
            () => provider.DeleteIdentityAsync(Issuer, "subject", CancellationToken.None));
        Assert.DoesNotContain(content, error.Message);
        Assert.Equal(1, handler.Calls);
    }

    /// <summary>Checks an unauthorized response invalidates the cached management token for the next attempt.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task UnauthorizedInvalidatesTokenWithoutRetryingDeletion()
    {
        var tokens = 0;
        var deletes = 0;
        var handler = new Handler((request, _) =>
        {
            if (request.Method == HttpMethod.Post)
                return Task.FromResult(Token($"token-{++tokens}"));

            deletes++;
            Assert.Equal($"token-{deletes}", request.Headers.Authorization!.Parameter);
            return Task.FromResult(new HttpResponseMessage(deletes == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound));
        });
        using var provider = CreateProvider(handler);
        await Assert.ThrowsAsync<IdentityProviderUnavailableException>(
            () => provider.DeleteIdentityAsync(Issuer, "subject", CancellationToken.None));
        Assert.Equal(1, deletes);
        await provider.DeleteIdentityAsync(Issuer, "subject", CancellationToken.None);
        Assert.Equal(2, tokens);
        Assert.Equal(2, deletes);
    }

    /// <summary>Checks transport failures and timeouts are surfaced for token and deletion requests.</summary>
    /// <param name="tokenRequest">Whether the failure occurs during the token request.</param>
    /// <param name="timeout">Whether to simulate a timeout rather than a transport error.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task SurfacesTransportErrorsAndTimeouts(bool tokenRequest, bool timeout)
    {
        var handler = new Handler((request, _) =>
        {
            if (!tokenRequest && request.Method == HttpMethod.Post)
                return Task.FromResult(Token("token"));
            throw timeout ? new OperationCanceledException("private timeout") : new HttpRequestException("private transport error");
        });
        using var provider = CreateProvider(handler);
        var error = await Assert.ThrowsAsync<IdentityProviderUnavailableException>(
            () => provider.DeleteIdentityAsync(Issuer, "subject", CancellationToken.None));
        Assert.Contains(timeout ? "timed out" : "could not be reached", error.Message);
        Assert.DoesNotContain("private", error.Message);
    }

    /// <summary>Checks caller cancellation remains cancellation rather than a provider timeout.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task PropagatesCallerCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new Handler((request, _) =>
        {
            if (request.Method == HttpMethod.Post)
                return Task.FromResult(Token("token"));
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        using var provider = CreateProvider(handler);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.DeleteIdentityAsync(Issuer, "subject", cancellation.Token));
    }

    private static Auth0IdentityProvider CreateProvider(Handler handler) =>
        new(new Auth0Settings(Issuer, "client", "secret"), handler);

    private static HttpResponseMessage Token(string token) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($"{{\"access_token\":\"{token}\",\"token_type\":\"Bearer\",\"expires_in\":3600}}",
            Encoding.UTF8, "application/json")
    };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request, cancellationToken);
        }
    }
}
