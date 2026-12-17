using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Serialization;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Organizations.Sso;
using Identity.Application.Identity;

namespace Identity.Auth0;

/// <summary>Creates Auth0 self-service tickets using dedicated management credentials.</summary>
public sealed class Auth0SelfServiceTickets : IEnterpriseConnectionDomains, ISsoSetupProvider, IDisposable
{
    private readonly Auth0Settings settings;
    private readonly HttpClient client;
    private readonly Auth0ManagementTokenProvider tokens;

    /// <summary>Creates a ticket client with its own management credentials.</summary>
    /// <param name="settings">The Auth0 tenant and dedicated client credentials.</param>
    public Auth0SelfServiceTickets(Auth0Settings settings)
        : this(settings, new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
    {
    }

    /// <summary>Creates a ticket client with a supplied HTTP handler.</summary>
    /// <param name="settings">The Auth0 tenant and dedicated client credentials.</param>
    /// <param name="handler">The HTTP handler owned by the client.</param>
    internal Auth0SelfServiceTickets(Auth0Settings settings, HttpMessageHandler handler)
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

    /// <summary>Creates a short-lived setup ticket for a named new connection.</summary>
    /// <remarks>Only call after enforcing organization-to-connection isolation for every affected login and invitation flow.</remarks>
    /// <param name="profileId">The configured self-service profile identifier.</param>
    /// <param name="connectionName">A server-generated, tenant-unique connection name.</param>
    /// <param name="enabledClientId">The application to enable for the connection.</param>
    /// <param name="operationId">The durable local issuance identifier used for provider log correlation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sensitive, short-lived ticket URI.</returns>
    public async Task<Uri> CreateAsync(string profileId, string connectionName, string enabledClientId,
        Guid operationId, CancellationToken cancellationToken)
    {
        ValidateConnectionName(connectionName);
        if (string.IsNullOrWhiteSpace(enabledClientId) || enabledClientId.Length > 128 ||
            enabledClientId.Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw new ArgumentException("The enabled client identifier is invalid.", nameof(enabledClientId));

        return await CreateTicketAsync(profileId, new
        {
            connection_config = new { name = connectionName, is_domain_connection = false, show_as_button = false },
            enabled_clients = new[] { enabledClientId },
            ttl_sec = 900,
            domain_aliases_config = new { domain_verification = "required" },
            use_for_organization_discovery = false,
            third_party_client_access_config = new { allow_configuration = false },
            universal_logout_config = new { allow_configuration = false }
        }, operationId, cancellationToken);
    }

    /// <summary>Creates a follow-up ticket for an existing, application-owned connection.</summary>
    /// <param name="profileId">The configured self-service profile identifier.</param>
    /// <param name="connectionId">The provider connection identifier.</param>
    /// <param name="operationId">The durable local issuance identifier used for provider log correlation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sensitive, short-lived ticket URI.</returns>
    public Task<Uri> CreateForExistingAsync(string profileId, string connectionId, Guid operationId, CancellationToken cancellationToken)
    {
        ValidateConnectionId(connectionId);
        return CreateTicketAsync(profileId, new
        {
            connection_id = connectionId,
            ttl_sec = 900,
            domain_aliases_config = new { domain_verification = "required" },
            use_for_organization_discovery = false,
            enabled_features = new { sso = true, domain_verification = true, provisioning = false },
            third_party_client_access_config = new { allow_configuration = false },
            universal_logout_config = new { allow_configuration = false }
        }, operationId, cancellationToken);
    }

    /// <summary>Finds the provider identifier for a reserved connection name.</summary>
    /// <param name="connectionName">The application-reserved connection name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The connection identifier, or null when the assistant has not created it.</returns>
    public async Task<string?> FindConnectionIdAsync(string connectionName, CancellationToken cancellationToken)
    {
        ValidateConnectionName(connectionName);
        try
        {
            var token = await tokens.GetAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"api/v2/connections?name={Uri.EscapeDataString(connectionName)}&fields=id,name,strategy&include_fields=true");
            request.Options.Set(Auth0IdentityProvider.SensitiveRequestKey, true);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                tokens.Invalidate(token);
            if (response.StatusCode != HttpStatusCode.OK)
                throw new IdentityProviderUnavailableException($"The identity provider returned HTTP {(int)response.StatusCode}.");
            var connections = await response.Content.ReadFromJsonAsync<ConnectionResponse[]>(cancellationToken);
            if (connections is null || connections.Length > 1)
                throw new IdentityProviderUnavailableException("The identity provider returned invalid connections.");
            if (connections.Length == 0)
                return null;
            var connection = connections[0];
            if (connection is null || !string.Equals(connection.Name, connectionName, StringComparison.Ordinal) ||
                !string.Equals(connection.Strategy, "oidc", StringComparison.Ordinal) ||
                string.IsNullOrEmpty(connection.Id) || connection.Id.Length > 128 ||
                connection.Id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '_' and not '-'))
                throw new IdentityProviderUnavailableException("The identity provider returned an invalid connection.");
            return connection.Id;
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

    private async Task<Uri> CreateTicketAsync(string profileId, object body, Guid operationId, CancellationToken cancellationToken)
    {
        ValidateProfileId(profileId);
        if (operationId == Guid.Empty)
            throw new ArgumentException("The issuance operation identifier is invalid.", nameof(operationId));

        try
        {
            var token = await tokens.GetAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"api/v2/self-service-profiles/{Uri.EscapeDataString(profileId)}/sso-ticket")
            {
                Content = JsonContent.Create(body)
            };
            request.Options.Set(Auth0IdentityProvider.SensitiveRequestKey, true);
            request.Headers.Add("X-Correlation-ID", operationId.ToString("N"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                tokens.Invalidate(token);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
                throw new SsoProviderException(SsoProviderFailure.Rejected);
            if (response.StatusCode == HttpStatusCode.Conflict)
                throw new SsoProviderException(SsoProviderFailure.Conflict);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new SsoProviderException(SsoProviderFailure.RateLimited);
            if (response.StatusCode != HttpStatusCode.Created)
                throw new IdentityProviderUnavailableException($"The identity provider returned HTTP {(int)response.StatusCode}.");

            var result = await response.Content.ReadFromJsonAsync<TicketResponse>(cancellationToken);
            var issuer = new Uri(settings.Issuer);
            var management = new Uri(settings.ManagementAudience);
            if (!Uri.TryCreate(result?.Ticket, UriKind.Absolute, out var ticket) ||
                ticket.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(ticket.UserInfo) ||
                ticket.AbsoluteUri.Length > 2048 ||
                (ticket.Authority != issuer.Authority && ticket.Authority != management.Authority))
                throw new IdentityProviderUnavailableException("The identity provider returned an invalid setup ticket.");
            _ = GetTicketId(ticket);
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
    public async Task RevokeAsync(string profileId, Uri ticket, CancellationToken cancellationToken)
    {
        ValidateProfileId(profileId);
        ArgumentNullException.ThrowIfNull(ticket);
        var issuer = new Uri(settings.Issuer);
        var management = new Uri(settings.ManagementAudience);
        if (!ticket.IsAbsoluteUri || ticket.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(ticket.UserInfo) ||
            ticket.AbsoluteUri.Length > 2048 ||
            (ticket.Authority != issuer.Authority && ticket.Authority != management.Authority))
            throw new ArgumentException("The setup ticket is invalid.", nameof(ticket));
        var id = GetTicketId(ticket);
        try
        {
            var token = await tokens.GetAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"api/v2/self-service-profiles/{Uri.EscapeDataString(profileId)}/sso-ticket/{Uri.EscapeDataString(id)}/revoke");
            request.Options.Set(Auth0IdentityProvider.SensitiveRequestKey, true);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                tokens.Invalidate(token);
            if (response.StatusCode != HttpStatusCode.Accepted)
                throw new IdentityProviderUnavailableException($"The identity provider returned HTTP {(int)response.StatusCode}.");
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

    private static string GetTicketId(Uri ticket)
    {
        if (ticket.AbsolutePath != "/self-service/connections-flow" || !string.IsNullOrEmpty(ticket.Fragment))
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid setup ticket.");
        var parameters = ticket.Query.TrimStart('?').Split('&');
        var values = parameters.Where(x => x.StartsWith("ticket=", StringComparison.Ordinal)).ToArray();
        if (values.Length != 1)
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid setup ticket.");
        var id = WebUtility.UrlDecode(values[0]["ticket=".Length..]);
        if (string.IsNullOrWhiteSpace(id) || id.Length > 1024 || id is "." or ".." ||
            id.Any(c => c is '/' or '\\' || char.IsControl(c)))
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid setup ticket.");
        return id;
    }

    /// <inheritdoc />
    public async Task<bool> IsEmailDomainAllowedAsync(InvitationConnection connection, string email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ValidateConnectionId(connection.Id);
        if (string.IsNullOrWhiteSpace(connection.Name))
            throw new InvalidOperationException("The enterprise connection binding is invalid.");
        if (!MailAddress.TryCreate(email, out var address) || !string.Equals(address.Address, email, StringComparison.Ordinal))
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid email address.");

        try
        {
            var result = await GetConnectionAsync(connection, cancellationToken);

            var emailDomain = NormalizeDomain(address.Host);
            if (emailDomain is null)
                return false;
            return result.DomainAliases?.Any(alias =>
                string.Equals(NormalizeDomain(alias), emailDomain, StringComparison.Ordinal)) == true;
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
    public async Task<bool> IsReadyAsync(InvitationConnection connection, string clientId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ValidateConnectionId(connection.Id);
        ValidateConnectionName(connection.Name);
        if (string.IsNullOrWhiteSpace(clientId) || clientId.Length > 128 ||
            clientId.Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw new ArgumentException("The enabled client identifier is invalid.", nameof(clientId));
        try
        {
            var options = await GetConnectionAsync(connection, cancellationToken);
            if (options.DomainAliases is not { Length: > 0 } ||
                options.DomainAliases.Any(alias => NormalizeDomain(alias) is null))
                return false;
            var token = await tokens.GetAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"api/v2/connections/{Uri.EscapeDataString(connection.Id)}/clients?take=2");
            request.Options.Set(Auth0IdentityProvider.SensitiveRequestKey, true);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                tokens.Invalidate(token);
            if (response.StatusCode != HttpStatusCode.OK)
                throw new IdentityProviderUnavailableException($"The identity provider returned HTTP {(int)response.StatusCode}.");
            var clients = await response.Content.ReadFromJsonAsync<EnabledClientsResponse>(cancellationToken);
            if (clients?.Clients is null)
                throw new IdentityProviderUnavailableException("The identity provider returned invalid enabled clients.");
            return string.IsNullOrEmpty(clients.Next) && clients.Clients.Length == 1 &&
                string.Equals(clients.Clients[0]?.ClientId, clientId, StringComparison.Ordinal);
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

    private async Task<ConnectionOptions> GetConnectionAsync(InvitationConnection connection, CancellationToken cancellationToken)
    {
        var token = await tokens.GetAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"api/v2/connections/{Uri.EscapeDataString(connection.Id)}?fields=id,name,strategy,options&include_fields=true");
        request.Options.Set(Auth0IdentityProvider.SensitiveRequestKey, true);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            tokens.Invalidate(token);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new IdentityProviderUnavailableException($"The identity provider returned HTTP {(int)response.StatusCode}.");
        var result = await response.Content.ReadFromJsonAsync<ConnectionResponse>(cancellationToken);
        if (result is null || !string.Equals(result.Id, connection.Id, StringComparison.Ordinal) ||
            !string.Equals(result.Name, connection.Name, StringComparison.Ordinal) ||
            !string.Equals(result.Strategy, "oidc", StringComparison.Ordinal) || result.Options is null)
            throw new IdentityProviderUnavailableException("The identity provider returned an invalid connection.");
        return result.Options;
    }

    private static void ValidateConnectionId(string connectionId)
    {
        if (string.IsNullOrWhiteSpace(connectionId) || connectionId.Length > 128 ||
            connectionId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '_' and not '-'))
            throw new ArgumentException("The connection identifier is invalid.", nameof(connectionId));
    }

    private static void ValidateProfileId(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId) || profileId.Length > 128 ||
            profileId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '_' and not '-'))
            throw new ArgumentException("The profile identifier is invalid.", nameof(profileId));
    }

    private static void ValidateConnectionName(string connectionName)
    {
        if (string.IsNullOrEmpty(connectionName) || connectionName.Length > 128 ||
            !char.IsAsciiLetterOrDigit(connectionName[0]) ||
            connectionName.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') ||
            connectionName.EndsWith('-') || connectionName.Contains("--", StringComparison.Ordinal))
            throw new ArgumentException("The connection name is invalid.", nameof(connectionName));
    }

    private static string? NormalizeDomain(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.EndsWith('.'))
            return null;
        try
        {
            var ascii = new IdnMapping().GetAscii(value).ToLowerInvariant();
            return Uri.CheckHostName(ascii) == UriHostNameType.Dns ? ascii : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Releases the management token provider and HTTP client.</summary>
    public void Dispose()
    {
        tokens.Dispose();
        client.Dispose();
    }

    private sealed record TicketResponse([property: JsonPropertyName("ticket")] string? Ticket);
    private sealed record ConnectionResponse(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("strategy")] string? Strategy,
        [property: JsonPropertyName("options")] ConnectionOptions? Options);
    private sealed record ConnectionOptions([property: JsonPropertyName("domain_aliases")] string[]? DomainAliases);
    private sealed record EnabledClientsResponse(
        [property: JsonPropertyName("clients")] EnabledClient[]? Clients,
        [property: JsonPropertyName("next")] string? Next);
    private sealed record EnabledClient([property: JsonPropertyName("client_id")] string? ClientId);
}
