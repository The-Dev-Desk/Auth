namespace Identity.Application.ProviderLogs;

/// <summary>Evaluates the age of a provider log checkpoint.</summary>
public static class ProviderLogCheckpointHealth
{
    /// <summary>Classifies a checkpoint relative to the current time and warning threshold.</summary>
    /// <param name="updatedAt">The checkpoint update time.</param>
    /// <param name="now">The current time.</param>
    /// <param name="warningThreshold">The maximum acceptable checkpoint age.</param>
    /// <returns>The checkpoint age classification.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The threshold is not positive.</exception>
    public static ProviderLogCheckpointState Evaluate(DateTimeOffset updatedAt, DateTimeOffset now, TimeSpan warningThreshold)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(warningThreshold, TimeSpan.Zero);

        var age = now - updatedAt;
        if (age < TimeSpan.Zero)
        {
            return ProviderLogCheckpointState.Future;
        }

        return age >= warningThreshold ? ProviderLogCheckpointState.Stale : ProviderLogCheckpointState.Current;
    }
}
