namespace Identity.Application.ProviderLogs;

/// <summary>Reads security-event pages from an identity provider.</summary>
public interface IProviderLogSource
{
    /// <summary>Gets the provider issuer associated with the events.</summary>
    string Issuer { get; }
    /// <summary>Gets the initial page URL used when no checkpoint exists.</summary>
    string InitialUrl { get; }
    /// <summary>Reads a page of events.</summary>
    /// <param name="url">The provider page URL.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The provider event page.</returns>
    Task<ProviderLogPage> ReadAsync(string url, CancellationToken cancellationToken);
}
