namespace Identity.Application.ProviderLogs;

/// <summary>Contains aggregate provider checkpoint health measurements.</summary>
/// <param name="Count">The number of checkpoints.</param>
/// <param name="FutureCount">The number of checkpoints with future timestamps.</param>
/// <param name="OldestAgeSeconds">The age of the oldest checkpoint in seconds.</param>
public sealed record ProviderCheckpointHealth(long Count, long FutureCount, double OldestAgeSeconds)
{
    /// <summary>Determines whether checkpoint measurements require operator attention.</summary>
    /// <param name="warningThreshold">The maximum acceptable checkpoint age.</param>
    /// <returns><see langword="true"/> when a checkpoint is missing, future-dated, or old.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The threshold is not positive.</exception>
    public bool RequiresAttention(TimeSpan warningThreshold)
    {
        return warningThreshold <= TimeSpan.Zero
            ? throw new ArgumentOutOfRangeException(nameof(warningThreshold))
            : Count == 0 || FutureCount > 0 || OldestAgeSeconds >= warningThreshold.TotalSeconds;
    }
}
