namespace Identity.Application.Operations;

/// <summary>Reads aggregate operational queue health.</summary>
public interface IOperationalMonitor
{
    /// <summary>Reads the current queue health measurements.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The monitored queue measurements.</returns>
    Task<IReadOnlyList<QueueHealth>> ReadAsync(CancellationToken cancellationToken);
}
