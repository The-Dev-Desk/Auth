using Identity.Application.ProviderLogs;
using Xunit;

namespace Identity.UnitTests.ProviderLogs;

/// <summary>Verifies provider-log retry delay calculation and validation.</summary>
public sealed class ProviderLogBackoffTests
{
    /// <summary>Checks exponential retry delays, jitter boundaries, and the maximum delay.</summary>
    /// <param name="failures">The consecutive failure count.</param>
    /// <param name="jitter">The jitter sample.</param>
    /// <param name="expectedSeconds">The expected delay in seconds.</param>
    [Theory]
    [InlineData(1, 0.5, 15)]
    [InlineData(2, 0.5, 30)]
    [InlineData(3, 0, 48)]
    [InlineData(3, 1, 72)]
    [InlineData(100, 1, 300)]
    public void RetriesUseBoundedExponentialJitter(int failures, double jitter, double expectedSeconds)
    {
        Assert.Equal(expectedSeconds, ProviderLogBackoff.Delay(TimeSpan.FromSeconds(15), failures, jitter).TotalSeconds, 6);
    }

    /// <summary>Checks a long base interval remains uncapped and invalid arguments are rejected.</summary>
    [Fact]
    public void LongerConfiguredIntervalIsNotCappedBelowItsBase()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), ProviderLogBackoff.Delay(TimeSpan.FromMinutes(10), 50, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProviderLogBackoff.Delay(TimeSpan.FromSeconds(1), 1, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProviderLogBackoff.Delay(TimeSpan.FromSeconds(15), 0, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProviderLogBackoff.Delay(TimeSpan.FromSeconds(15), 1, double.NaN));
    }
}
