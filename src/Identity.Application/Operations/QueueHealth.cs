namespace Identity.Application.Operations;

/// <summary>Contains aggregate delivery queue measurements.</summary>
/// <param name="Queue">The queue identifier.</param>
/// <param name="Due">The number of due items.</param>
/// <param name="DeadLettered">The number of dead-lettered items.</param>
/// <param name="OldestDueSeconds">The age of the oldest due item in seconds.</param>
public sealed record QueueHealth(string Queue, long Due, long DeadLettered, double OldestDueSeconds)
{
    /// <summary>Determines whether dead letters or queue age require operator attention.</summary>
    /// <param name="oldestDueWarning">The warning threshold for the oldest due item.</param>
    /// <returns><see langword="true"/> when the queue requires attention.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The threshold is not positive.</exception>
    public bool RequiresAttention(TimeSpan oldestDueWarning)
    {
        return oldestDueWarning <= TimeSpan.Zero
            ? throw new ArgumentOutOfRangeException(nameof(oldestDueWarning))
            : DeadLettered > 0 || OldestDueSeconds >= oldestDueWarning.TotalSeconds;
    }
}
