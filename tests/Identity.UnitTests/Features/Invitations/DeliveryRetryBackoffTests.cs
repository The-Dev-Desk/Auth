using Identity.Application.Features.Invitations.Delivery;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies invitation delivery retry backoff and input validation.</summary>
public sealed class DeliveryRetryBackoffTests
{
    /// <summary>Checks exponential delay, jitter boundaries, and the retry delay cap.</summary>
    /// <param name="attempts">The delivery attempt count.</param>
    /// <param name="jitter">The jitter sample.</param>
    /// <param name="expectedSeconds">The expected delay in seconds.</param>
    [Theory]
    [InlineData(1, 0, 24)]
    [InlineData(1, 0.5, 30)]
    [InlineData(1, 1, 36)]
    [InlineData(2, 0.5, 60)]
    [InlineData(8, 0, 2880)]
    [InlineData(8, 1, 3600)]
    [InlineData(100, 0.5, 3600)]
    public void UsesBoundedExponentialJitter(int attempts, double jitter, double expectedSeconds)
    {
        Assert.Equal(expectedSeconds, DeliveryRetryBackoff.Calculate(attempts, jitter).TotalSeconds, 6);
    }

    /// <summary>Checks that invalid attempt counts and jitter samples are rejected.</summary>
    [Fact]
    public void RejectsInvalidInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DeliveryRetryBackoff.Calculate(0, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeliveryRetryBackoff.Calculate(1, -0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeliveryRetryBackoff.Calculate(1, 1.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeliveryRetryBackoff.Calculate(1, double.NaN));
    }
}
