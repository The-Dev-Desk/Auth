using Identity.Application.ProviderLogs;
using Xunit;

namespace Identity.UnitTests.ProviderLogs;

/// <summary>Verifies checkpoint staleness and aggregate provider-log health.</summary>
public sealed class ProviderLogCheckpointHealthTests
{
    /// <summary>Checks future, current, and stale states at the staleness boundary.</summary>
    [Fact]
    public void DistinguishesFutureCurrentAndStaleCheckpointsAtThreshold()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var threshold = TimeSpan.FromMinutes(10);

        Assert.Equal(ProviderLogCheckpointState.Future, ProviderLogCheckpointHealth.Evaluate(now.AddTicks(1), now, threshold));
        Assert.Equal(ProviderLogCheckpointState.Current, ProviderLogCheckpointHealth.Evaluate(now, now, threshold));
        Assert.Equal(ProviderLogCheckpointState.Current, ProviderLogCheckpointHealth.Evaluate(now - threshold + TimeSpan.FromTicks(1), now, threshold));
        Assert.Equal(ProviderLogCheckpointState.Stale, ProviderLogCheckpointHealth.Evaluate(now - threshold, now, threshold));
        Assert.Equal(ProviderLogCheckpointState.Stale, ProviderLogCheckpointHealth.Evaluate(now - threshold - TimeSpan.FromTicks(1), now, threshold));
    }

    /// <summary>Checks offset-independent instant comparison and rejection of nonpositive thresholds.</summary>
    [Fact]
    public void ComparesInstantsAndRejectsNonpositiveThresholds()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(ProviderLogCheckpointState.Current,
            ProviderLogCheckpointHealth.Evaluate(now.ToOffset(TimeSpan.FromHours(5)), now, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProviderLogCheckpointHealth.Evaluate(now, now, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProviderLogCheckpointHealth.Evaluate(now, now, TimeSpan.FromTicks(-1)));
    }

    /// <summary>Checks aggregate health for missing, failed, current, and stale checkpoints.</summary>
    [Fact]
    public void AggregateHealthRequiresAnExistingCurrentCheckpointAndValidThreshold()
    {
        var threshold = TimeSpan.FromSeconds(600);
        Assert.True(new ProviderCheckpointHealth(0, 0, 0).RequiresAttention(threshold));
        Assert.True(new ProviderCheckpointHealth(1, 1, -1).RequiresAttention(threshold));
        Assert.False(new ProviderCheckpointHealth(1, 0, 599.999).RequiresAttention(threshold));
        Assert.True(new ProviderCheckpointHealth(1, 0, 600).RequiresAttention(threshold));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProviderCheckpointHealth(1, 0, 0).RequiresAttention(TimeSpan.Zero));
    }
}
