using Identity.Application.Operations;
using Xunit;

namespace Identity.UnitTests.Operations;

/// <summary>Verifies queue attention thresholds and their validation.</summary>
public sealed class QueueHealthTests
{
    /// <summary>Checks dead letters and the inclusive oldest-due warning threshold.</summary>
    /// <param name="failed">The dead-letter count.</param>
    /// <param name="oldestSeconds">The oldest due age in seconds.</param>
    /// <param name="expected">Whether attention is expected.</param>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 299.999, false)]
    [InlineData(0, 300, true)]
    [InlineData(0, 301, true)]
    [InlineData(1, 0, true)]
    public void WarningUsesDeadLettersOrInclusiveOldestDueThreshold(long failed, double oldestSeconds, bool expected)
    {
        var queue = new QueueHealth("outbox", 1, failed, oldestSeconds);
        Assert.Equal(expected, queue.RequiresAttention(TimeSpan.FromSeconds(300)));
    }

    /// <summary>Checks that a zero warning threshold is rejected.</summary>
    [Fact]
    public void NonPositiveWarningThresholdIsRejected()
    {
        var queue = new QueueHealth("outbox", 0, 0, 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => queue.RequiresAttention(TimeSpan.Zero));
    }
}
