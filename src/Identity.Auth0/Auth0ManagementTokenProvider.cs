using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Identity.Application.Identity;

namespace Identity.Auth0;

/// <summary>Obtains management API bearer tokens and caches them within their safe lifetime.</summary>
/// <param name="client">The HTTP client used to request tokens.</param>
/// <param name="settings">The issuer and client credentials.</param>
/// <param name="timeProvider">The monotonic clock used to evaluate cached token expiry.</param>
internal sealed class Auth0ManagementTokenProvider(HttpClient client, Auth0Settings settings, TimeProvider timeProvider) : IDisposable
{
    private static readonly TimeSpan MaximumCacheLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim refreshLock = new(1, 1);
    private CachedToken? cached;

    /// <summary>Returns a valid cached token or serializes a client-credentials token refresh.</summary>
    /// <param name="cancellationToken">The token used to cancel waiting and HTTP requests.</param>
    /// <returns>The management API bearer token.</returns>
    public async Task<string> GetAsync(CancellationToken cancellationToken)
    {
        var token = Volatile.Read(ref cached);

        if (IsValid(token))
        {
            return token!.Value;
        }

        await refreshLock.WaitAsync(cancellationToken);

        try
        {
            token = Volatile.Read(ref cached);

            if (IsValid(token))
            {
                return token!.Value;
            }

            var startedAt = timeProvider.GetTimestamp();
            using var request = new HttpRequestMessage(HttpMethod.Post, "oauth/token")
            {
                Content = JsonContent.Create(new
                {
                    grant_type = "client_credentials",
                    client_id = settings.ClientId,
                    client_secret = settings.ClientSecret,
                    audience = settings.Issuer + "api/v2/"
                })
            };
            request.Options.Set(Auth0IdentityProvider.SensitiveRequestKey, true);
            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new IdentityProviderUnavailableException($"The identity provider returned HTTP {(int)response.StatusCode}.");
            }

            var result = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);

            if (string.IsNullOrWhiteSpace(result?.AccessToken) || !string.Equals(result.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
            {
                throw new IdentityProviderUnavailableException("The identity provider returned an invalid management token.");
            }

            _ = new AuthenticationHeaderValue("Bearer", result.AccessToken);

            if (result.ExpiresIn is not null && (result.ExpiresIn <= 0 || timeProvider.GetElapsedTime(startedAt).TotalSeconds >= result.ExpiresIn))
            {
                throw new IdentityProviderUnavailableException("The identity provider returned an expired management token.");
            }

            if (result.ExpiresIn > ExpiryMargin.TotalSeconds)
            {
                var lifetime = TimeSpan.FromSeconds(Math.Min(result.ExpiresIn.Value - ExpiryMargin.TotalSeconds, MaximumCacheLifetime.TotalSeconds));
                Volatile.Write(ref cached, new CachedToken(result.AccessToken, startedAt, lifetime));
            }
            else
            {
                Volatile.Write(ref cached, null);
            }

            return result.AccessToken;
        }
        finally
        {
            refreshLock.Release();
        }
    }

    /// <summary>Clears the cache only if it still contains the rejected token.</summary>
    /// <param name="token">The bearer token rejected by the provider.</param>
    public void Invalidate(string token)
    {
        var current = Volatile.Read(ref cached);

        if (current is not null && string.Equals(current.Value, token, StringComparison.Ordinal))
        {
            Interlocked.CompareExchange(ref cached, null, current);
        }
    }

    private bool IsValid(CachedToken? token) => token is not null &&
        timeProvider.GetElapsedTime(token.StartedAt) < token.Lifetime;

    /// <inheritdoc />
    public void Dispose() => refreshLock.Dispose();

    private sealed record CachedToken(string Value, long StartedAt, TimeSpan Lifetime);

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("token_type")] string? TokenType, [property: JsonPropertyName("expires_in")] long? ExpiresIn);
}
