namespace Identity.Application.ProviderLogs;

/// <summary>Calculates bounded delays after provider log polling failures.</summary>
public static class ProviderLogBackoff
{
    /// <summary>Calculates an exponentially increasing, jittered polling delay.</summary>
    /// <param name="interval">The configured polling interval.</param>
    /// <param name="consecutiveFailures">The number of consecutive failures.</param>
    /// <param name="jitter">A finite jitter value between zero and one.</param>
    /// <returns>The bounded polling delay.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An argument is outside its permitted range.</exception>
    public static TimeSpan Delay(TimeSpan interval, int consecutiveFailures, double jitter)
    {
        if (interval < TimeSpan.FromSeconds(5) || interval > TimeSpan.FromHours(1))
        {
            throw new ArgumentOutOfRangeException(nameof(interval));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(consecutiveFailures, 1);

        if (!double.IsFinite(jitter) || jitter < 0 || jitter > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(jitter));
        }

        var maximum = Math.Max(300, interval.TotalSeconds);
        var seconds = interval.TotalSeconds * Math.Pow(2, Math.Min(consecutiveFailures - 1, 16));

        return TimeSpan.FromSeconds(Math.Min(maximum, seconds * (0.8 + jitter * 0.4)));
    }
}
