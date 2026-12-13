namespace Identity.Application.ProviderLogs;

/// <summary>Reads aggregate provider checkpoint health measurements.</summary>
public interface IProviderCheckpointMonitor
{
    /// <summary>Reads the current checkpoint health measurements.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The aggregate checkpoint health.</returns>
    Task<ProviderCheckpointHealth> ReadAsync(CancellationToken cancellationToken);
}
