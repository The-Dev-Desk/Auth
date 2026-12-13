namespace Identity.Application.ProviderLogs;

/// <summary>Persists provider log checkpoints and processed pages.</summary>
public interface IProviderLogStore
{
    /// <summary>Gets an existing checkpoint or creates one with the supplied initial URL.</summary>
    /// <param name="issuer">The provider issuer.</param>
    /// <param name="initialUrl">The initial URL when no checkpoint exists.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The current checkpoint.</returns>
    Task<ProviderLogCheckpoint> GetOrCreateAsync(string issuer, string initialUrl, CancellationToken cancellationToken);
    /// <summary>Commits a page if the checkpoint still matches the expected version and position.</summary>
    /// <param name="issuer">The provider issuer.</param>
    /// <param name="checkpoint">The expected checkpoint.</param>
    /// <param name="page">The page to commit.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns><see langword="true"/> if committed; <see langword="false"/> if the checkpoint changed.</returns>
    Task<bool> CommitAsync(string issuer, ProviderLogCheckpoint checkpoint, ProviderLogPage page, CancellationToken cancellationToken);
}
