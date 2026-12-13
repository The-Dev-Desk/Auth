using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Identity.Application.Identity;
using Identity.Application.ProviderLogs;

namespace Identity.Auth0;

/// <summary>Reads security-event pages from the Auth0 Management API.</summary>
public sealed class Auth0ProviderLogSource : IProviderLogSource, IDisposable
{
    private static readonly Regex LinkPattern = new("<(?<url>[^<>]+)>(?<parameters>[^<]*)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex RelationPattern = new(";\\s*rel\\s*=\\s*(?:\"(?<value>[^\"]*)\"|(?<value>[^;,\\s]+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private readonly HttpClient client;
    private readonly Auth0ManagementTokenProvider tokens;
    private readonly Auth0ProviderLogUrlValidator urlValidator = new();

    /// <summary>Initializes an Auth0 provider log source.</summary>
    /// <param name="settings">The Auth0 issuer and management API credentials.</param>
    /// <param name="initialLogId">The first provider log ID to request when no checkpoint exists.</param>
    public Auth0ProviderLogSource(Auth0Settings settings, string initialLogId)
        : this(settings, initialLogId, new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        })
    {
    }

    /// <summary>Initializes a log source with a supplied HTTP transport and starting cursor.</summary>
    /// <param name="settings">The Auth0 issuer and management API credentials.</param>
    /// <param name="initialLogId">The initial provider log cursor.</param>
    /// <param name="handler">The HTTP handler owned by the source.</param>
    internal Auth0ProviderLogSource(Auth0Settings settings, string initialLogId, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (string.IsNullOrWhiteSpace(initialLogId) || initialLogId.Length > 256 ||
            !initialLogId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new ArgumentException("The initial provider log ID is invalid.", nameof(initialLogId));
        }

        Issuer = settings.Issuer;
        InitialUrl = new Uri(new Uri(Issuer), $"api/v2/logs?from={Uri.EscapeDataString(initialLogId)}&take=100").AbsoluteUri;
        urlValidator.Validate(Issuer, InitialUrl);
        client = new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = new Uri(Issuer),
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };
        tokens = new Auth0ManagementTokenProvider(client, settings, TimeProvider.System);
    }

    /// <inheritdoc />
    public string Issuer { get; }

    /// <inheritdoc />
    public string InitialUrl { get; }

    /// <inheritdoc />
    public async Task<ProviderLogPage> ReadAsync(string url, CancellationToken cancellationToken)
    {
        urlValidator.Validate(Issuer, url);

        try
        {
            var token = await tokens.GetAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Options.Set(Auth0IdentityProvider.SensitiveRequestKey, true);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                tokens.Invalidate(token);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new ProviderLogUnavailableException($"Provider log retrieval returned HTTP {(int)response.StatusCode}.");
            }

            var next = ReadNextUrl(response);
            var rows = await response.Content.ReadFromJsonAsync<List<LogEntry>>(cancellationToken);

            if (rows is null || rows.Count > 100 || (rows.Count > 0 && urlValidator.SamePosition(Issuer, next, url)))
            {
                throw new ProviderLogUnavailableException("The provider returned an invalid log page.");
            }

            var events = new List<ProviderLogEvent>(rows.Count);

            foreach (var row in rows)
            {
                if (row is null || string.IsNullOrWhiteSpace(row.Id) || Encoding.UTF8.GetByteCount(row.Id) > 256 ||
                    string.IsNullOrWhiteSpace(row.Type) || row.Type.Length > 64 || row.Date is null ||
                    (row.Subject is not null && Encoding.UTF8.GetByteCount(row.Subject) > 512))
                {
                    throw new ProviderLogUnavailableException("The provider returned an invalid log event.");
                }

                var kind = row.Type switch
                {
                    "s" or "scoa" or "sdel" or "sens" => ProviderLogEventKind.LoginSucceeded,
                    "f" or "fp" or "fu" or "fcoa" or "fens" => ProviderLogEventKind.LoginFailed,
                    _ => ProviderLogEventKind.Other
                };
                events.Add(new ProviderLogEvent(row.Id, kind, string.IsNullOrWhiteSpace(row.Subject) ? null : row.Subject,
                    row.Date.Value.ToUniversalTime()));
            }

            return new ProviderLogPage(next, events);
        }
        catch (IdentityProviderUnavailableException)
        {
            throw new ProviderLogUnavailableException("The provider management token could not be obtained.");
        }
        catch (HttpRequestException)
        {
            throw new ProviderLogUnavailableException("The provider log endpoint could not be reached.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderLogUnavailableException("The provider log request timed out.");
        }
        catch (JsonException)
        {
            throw new ProviderLogUnavailableException("The provider returned an invalid log response.");
        }
        catch (FormatException)
        {
            throw new ProviderLogUnavailableException("The provider returned an invalid response.");
        }
        catch (RegexMatchTimeoutException)
        {
            throw new ProviderLogUnavailableException("The provider returned an invalid pagination header.");
        }
    }

    /// <summary>Releases the management-token provider and HTTP client.</summary>
    public void Dispose()
    {
        tokens.Dispose();
        client.Dispose();
    }

    private string ReadNextUrl(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Link", out var headers))
        {
            throw new ProviderLogUnavailableException("The provider omitted its next-page link.");
        }

        var links = new List<string>();

        foreach (var header in headers)
        {
            if (header.Length > 8192)
            {
                throw new ProviderLogUnavailableException("The provider returned an invalid pagination header.");
            }

            foreach (Match match in LinkPattern.Matches(header))
            {
                foreach (Match relation in RelationPattern.Matches(match.Groups["parameters"].Value))
                {
                    if (relation.Groups["value"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("next", StringComparer.OrdinalIgnoreCase))
                    {
                        links.Add(match.Groups["url"].Value);
                    }
                }
            }
        }

        if (links.Count != 1 || !Uri.TryCreate(new Uri(Issuer), links[0], out var next))
        {
            throw new ProviderLogUnavailableException("The provider returned an invalid next-page link.");
        }

        try
        {
            return urlValidator.Validate(Issuer, next.AbsoluteUri).AbsoluteUri;
        }
        catch (ArgumentException)
        {
            throw new ProviderLogUnavailableException("The provider returned an invalid next-page link.");
        }
    }

    private sealed record LogEntry([property: JsonPropertyName("log_id")] string? Id,
        [property: JsonPropertyName("type")] string? Type, [property: JsonPropertyName("user_id")] string? Subject,
        [property: JsonPropertyName("date")] DateTimeOffset? Date);
}
