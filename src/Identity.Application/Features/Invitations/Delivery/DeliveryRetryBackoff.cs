namespace Identity.Application.Features.Invitations.Delivery;

/// <summary>Calculates bounded invitation delivery retry delays.</summary>
public static class DeliveryRetryBackoff
{
    /// <summary>Calculates an exponential retry delay with jitter.</summary>
    /// <param name="attempts">The number of delivery attempts.</param>
    /// <param name="jitter">A finite jitter value between zero and one.</param>
    /// <returns>The bounded retry delay.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An argument is outside its permitted range.</exception>
    public static TimeSpan Calculate(int attempts, double jitter)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);

        if (!double.IsFinite(jitter) || jitter < 0 || jitter > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(jitter));
        }

        var seconds = Math.Min(3600, 30 * Math.Pow(2, Math.Clamp(attempts - 1, 0, 7)));

        return TimeSpan.FromSeconds(Math.Min(3600, seconds * (0.8 + jitter * 0.4)));
    }
}
