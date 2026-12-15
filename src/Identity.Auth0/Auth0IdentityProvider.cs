using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Identity.Application.Identity;

namespace Identity.Auth0;

/// <summary>Manages trusted identities with Auth0.</summary>
public sealed class Auth0IdentityProvider : IIdentityProvider, IVerificationEmailProvider, IIdentityDeletionProvider, IDisposable
{
    /// <summary>The request option marking an outgoing request as sensitive.</summary>
    public static readonly HttpRequestOptionsKey<bool> SensitiveRequestKey = new("Identity.SensitiveRequest");

    private readonly Auth0Settings settings;
    private readonly HttpClient client;
    private readonly Auth0ManagementTokenProvider tokens;

    /// <summary>Initializes an Auth0 identity provider.</summary>
    /// <param name="settings">The Auth0 issuer and management API credentials.</param>
    public Auth0IdentityProvider(Auth0Settings settings)
        : this(settings, new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
    {
    }

    /// <summary>Initializes an identity provider with a supplied HTTP transport.</summary>
    /// <param name="settings">The Auth0 issuer and management API credentials.</param>
    /// <param name="handler">The HTTP handler owned by the provider.</param>
    internal Auth0IdentityProvider(Auth0Settings settings, HttpMessageHandler handler)
    {
        this.settings = settings;
        client = new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = new Uri(settings.Issuer),
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 256 * 1024
        };
        tokens = new Auth0ManagementTokenProvider(client, settings, TimeProvider.System);
    }

    /// <inheritdoc />
    public async Task<IdentityProfile> GetProfileAsync(string issuer, string subject, CancellationToken cancellationToken)
    {
        if (!string.Equals(issuer, settings.Issuer, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The authenticated issuer does not match the configured identity provider.");
        }

        if (string.IsNullOrWhiteSpace(subject) || subject is "." or ".." || subject.Any(c => c is '/' or '\\' || char.IsControl(c)))
        {
            throw new InvalidOperationException("The authenticated subject is not a valid Auth0 user identifier.");
        }

        try
        {
            var token = await tokens.GetAsync(cancellationToken);

            using var profileRequest = new HttpRequestMessage(HttpMethod.Get,
                $"api/v2/users/{Uri.EscapeDataString(subject)}?fields=user_id,email,email_verified,name,nickname&include_fields=true");
            profileRequest.Options.Set(SensitiveRequestKey, true);
            profileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var profileResponse = await client.SendAsync(profileRequest, cancellationToken);

            if (profileResponse.StatusCode == HttpStatusCode.Unauthorized)
            {
                tokens.Invalidate(token);
            }

            EnsureSuccess(profileResponse);
            var profile = await profileResponse.Content.ReadFromJsonAsync<UserResponse>(cancellationToken);

            if (profile is null || !string.Equals(profile.UserId, subject, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(profile.Email))
            {
                throw new IdentityProviderUnavailableException("The identity provider returned an invalid user profile.");
            }

            var name = !string.IsNullOrWhiteSpace(profile.Name) ? profile.Name :
                !string.IsNullOrWhiteSpace(profile.Nickname) ? profile.Nickname : profile.Email;

            return new IdentityProfile(issuer, subject, profile.Email, profile.EmailVerified == true, name);
        }
        catch (HttpRequestException)
        {
            throw new IdentityProviderUnavailableException("The identity provider could not be reached.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IdentityProviderUnavailableException("The identity provider request timed out.");
        }
        catch (JsonException)
        {
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid response.");
        }
        catch (FormatException)
        {
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid response.");
        }
    }

    /// <inheritdoc />
    public async Task RequestVerificationAsync(string issuer, string subject, CancellationToken cancellationToken)
    {
        if (!string.Equals(issuer, settings.Issuer, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(subject) || subject is "." or ".." ||
            subject.Any(c => c is '/' or '\\' || char.IsControl(c)))
            throw new InvalidOperationException("The authenticated identity is invalid.");

        try
        {
            var token = await tokens.GetAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/v2/jobs/verification-email")
            {
                Content = settings.VerificationEmailClientId is null
                    ? JsonContent.Create(new { user_id = subject })
                    : JsonContent.Create(new { user_id = subject, client_id = settings.VerificationEmailClientId })
            };
            request.Options.Set(SensitiveRequestKey, true);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                tokens.Invalidate(token);
            EnsureSuccess(response);
            if (response.StatusCode != HttpStatusCode.Created)
                throw new IdentityProviderUnavailableException("The identity provider returned an unexpected response.");
        }
        catch (HttpRequestException)
        {
            throw new IdentityProviderUnavailableException("The identity provider could not be reached.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IdentityProviderUnavailableException("The identity provider request timed out.");
        }
        catch (JsonException)
        {
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid response.");
        }
        catch (FormatException)
        {
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid response.");
        }
    }

    /// <inheritdoc />
    public async Task DeleteIdentityAsync(string issuer, string subject, CancellationToken cancellationToken)
    {
        if (!string.Equals(issuer, settings.Issuer, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(subject) || subject is "." or ".." ||
            subject.Any(c => c is '/' or '\\' || char.IsControl(c)))
            throw new InvalidOperationException("The authenticated identity is invalid.");

        try
        {
            var token = await tokens.GetAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"api/v2/users/{Uri.EscapeDataString(subject)}");
            request.Options.Set(SensitiveRequestKey, true);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                tokens.Invalidate(token);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return;
            EnsureSuccess(response);
            if (response.StatusCode != HttpStatusCode.NoContent)
                throw new IdentityProviderUnavailableException("The identity provider returned an unexpected response.");
        }
        catch (HttpRequestException)
        {
            throw new IdentityProviderUnavailableException("The identity provider could not be reached.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IdentityProviderUnavailableException("The identity provider request timed out.");
        }
        catch (JsonException)
        {
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid response.");
        }
        catch (FormatException)
        {
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid response.");
        }
    }

    /// <summary>Releases the management-token provider and HTTP client.</summary>
    public void Dispose()
    {
        tokens.Dispose();
        client.Dispose();
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new IdentityProviderUnavailableException($"The identity provider returned HTTP {(int)response.StatusCode}.");
        }
    }

    private sealed record UserResponse(
        [property: JsonPropertyName("user_id")] string? UserId,
        [property: JsonPropertyName("email")] string? Email,
        [property: JsonPropertyName("email_verified")] bool? EmailVerified,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("nickname")] string? Nickname);
}
