using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Identity.Application.Features.Invitations.Prepare;
using Identity.Application.Identity;

namespace Identity.Auth0;

/// <summary>Manages trusted identities with Auth0.</summary>
public sealed class Auth0IdentityProvider : IIdentityProvider, IDisplayNameProvider, IVerificationTicketProvider, IIdentityDeletionProvider, IInvitationAccountLookup, IDisposable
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
                $"api/v2/users/{Uri.EscapeDataString(subject)}?fields=user_id,email,email_verified,name,nickname,identities&include_fields=true");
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

            var connection = profile.Identities is [{ Connection: { } single }] &&
                !string.IsNullOrWhiteSpace(single) ? single : null;
            return new IdentityProfile(issuer, subject, profile.Email, profile.EmailVerified == true, name, connection);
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
    public async Task<string?> GetDisplayNameAsync(string issuer, string subject, CancellationToken cancellationToken)
    {
        return await AccessDisplayNameAsync(issuer, subject, null, cancellationToken);
    }

    /// <inheritdoc />
    public async Task SetDisplayNameAsync(string issuer, string subject, string displayName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        var saved = await AccessDisplayNameAsync(issuer, subject, displayName, cancellationToken);
        if (!string.Equals(saved, displayName, StringComparison.Ordinal))
            throw new IdentityProviderUnavailableException("The identity provider did not confirm the display name.");
    }

    private async Task<string?> AccessDisplayNameAsync(string issuer, string subject, string? displayName, CancellationToken cancellationToken)
    {
        if (!string.Equals(issuer, settings.Issuer, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(subject) || subject is "." or ".." ||
            subject.Any(c => c is '/' or '\\' || char.IsControl(c)))
            throw new InvalidOperationException("The authenticated identity is invalid.");

        try
        {
            var token = await tokens.GetAsync(cancellationToken);
            var path = $"api/v2/users/{Uri.EscapeDataString(subject)}";
            using var request = new HttpRequestMessage(displayName is null ? HttpMethod.Get : HttpMethod.Patch,
                displayName is null ? $"{path}?fields=user_id,user_metadata&include_fields=true" : path);
            if (displayName is not null)
                request.Content = JsonContent.Create(new { user_metadata = new { identity_display_name = displayName } });
            request.Options.Set(SensitiveRequestKey, true);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                tokens.Invalidate(token);
            EnsureSuccess(response);
            if (response.StatusCode != HttpStatusCode.OK)
                throw new IdentityProviderUnavailableException("The identity provider returned an unexpected response.");
            var profile = await response.Content.ReadFromJsonAsync<DisplayNameResponse>(cancellationToken);
            if (profile is null || !string.Equals(profile.UserId, subject, StringComparison.Ordinal))
                throw new IdentityProviderUnavailableException("The identity provider returned an invalid user profile.");
            return profile.Metadata?.DisplayName;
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
    public async Task<Uri> CreateVerificationTicketAsync(string issuer, string subject, Uri resultUrl, int lifetimeSeconds,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(issuer, settings.Issuer, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(subject) || subject is "." or ".." ||
            subject.Any(c => c is '/' or '\\' || char.IsControl(c)))
            throw new InvalidOperationException("The authenticated identity is invalid.");

        ArgumentNullException.ThrowIfNull(resultUrl);
        if (!resultUrl.IsAbsoluteUri || resultUrl.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(resultUrl.UserInfo) || resultUrl.AbsoluteUri.Length > 2048)
            throw new ArgumentException("The verification return URL must be a valid HTTPS URL.", nameof(resultUrl));
        if (lifetimeSeconds is < 600 or > 604800)
            throw new ArgumentOutOfRangeException(nameof(lifetimeSeconds));

        try
        {
            var token = await tokens.GetAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/v2/tickets/email-verification")
            {
                Content = JsonContent.Create(new { user_id = subject, result_url = resultUrl.AbsoluteUri, ttl_sec = lifetimeSeconds })
            };
            request.Options.Set(SensitiveRequestKey, true);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                tokens.Invalidate(token);
            EnsureSuccess(response);
            if (response.StatusCode != HttpStatusCode.Created)
                throw new IdentityProviderUnavailableException("The identity provider returned an unexpected response.");

            var result = await response.Content.ReadFromJsonAsync<VerificationTicketResponse>(cancellationToken);
            var issuerOrigin = new Uri(settings.Issuer);
            var managementOrigin = new Uri(settings.ManagementAudience);
            if (!Uri.TryCreate(result?.Ticket, UriKind.Absolute, out var ticket) ||
                ticket.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(ticket.UserInfo) ||
                ticket.AbsoluteUri.Length > 2048 ||
                (ticket.Authority != issuerOrigin.Authority && ticket.Authority != managementOrigin.Authority))
                throw new IdentityProviderUnavailableException("The identity provider returned an invalid verification ticket.");

            return ticket;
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
    public async Task<InvitationAccountStatus> FindAsync(string email, CancellationToken cancellationToken)
    {
        if (settings.InvitationConnection is null)
            return InvitationAccountStatus.Unknown;

        try
        {
            var token = await tokens.GetAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"api/v2/users-by-email?email={Uri.EscapeDataString(email.ToLowerInvariant())}&fields=email,identities&include_fields=true");
            request.Options.Set(SensitiveRequestKey, true);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                tokens.Invalidate(token);
            EnsureSuccess(response);
            if (response.StatusCode != HttpStatusCode.OK)
                throw new IdentityProviderUnavailableException("The identity provider returned an unexpected response.");
            var users = await response.Content.ReadFromJsonAsync<AccountLookupUser?[]>(cancellationToken);
            if (users is null || users.Length >= 100 || users.Any(user => user?.Identities is not { Length: > 0 } ||
                !string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase) ||
                user.Identities.Any(identity => string.IsNullOrWhiteSpace(identity?.Connection))))
                throw new IdentityProviderUnavailableException("The identity provider returned an invalid account lookup.");

            var matches = users.Count(user => user!.Identities!.Any(identity =>
                string.Equals(identity!.Connection, settings.InvitationConnection, StringComparison.Ordinal)));
            return matches switch
            {
                0 => InvitationAccountStatus.New,
                1 => InvitationAccountStatus.Existing,
                _ => InvitationAccountStatus.Unknown
            };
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
        [property: JsonPropertyName("nickname")] string? Nickname,
        [property: JsonPropertyName("identities")] AccountLookupIdentity?[]? Identities);

    private sealed record DisplayNameResponse([property: JsonPropertyName("user_id")] string? UserId,
        [property: JsonPropertyName("user_metadata")] DisplayNameMetadata? Metadata);

    private sealed record DisplayNameMetadata([property: JsonPropertyName("identity_display_name")] string? DisplayName);

    private sealed record VerificationTicketResponse([property: JsonPropertyName("ticket")] string? Ticket);

    private sealed record AccountLookupUser(
        [property: JsonPropertyName("email")] string? Email,
        [property: JsonPropertyName("identities")] AccountLookupIdentity?[]? Identities);
    private sealed record AccountLookupIdentity([property: JsonPropertyName("connection")] string? Connection);
}
