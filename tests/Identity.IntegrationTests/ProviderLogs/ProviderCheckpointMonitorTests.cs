using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Operations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.ProviderLogs;

/// <summary>Tests provider checkpoint health reporting and privacy boundaries.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
public sealed class ProviderCheckpointMonitorTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Reports missing, stale, and future checkpoints without exposing issuer values or URLs.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReportsMissingOldAndFutureCheckpointsWithoutReturningIssuerOrUrl()
    {
        await using var db = fixture.CreateContext();
        var monitor = new ProviderCheckpointMonitorStore(db);
        var empty = await monitor.ReadAsync(CancellationToken.None);
        Assert.Equal(0, empty.Count);
        Assert.True(empty.RequiresAttention(TimeSpan.FromMinutes(10)));

        db.ProviderCheckpoints.AddRange(
            new ProviderCheckpoint { Issuer = "https://one.example.invalid/", NextUrl = "https://one.example.invalid/api/v2/logs?from=one&take=100", UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-20), Version = 1 },
            new ProviderCheckpoint { Issuer = "https://two.example.invalid/", NextUrl = "https://two.example.invalid/api/v2/logs?from=two&take=100", UpdatedAt = DateTimeOffset.UtcNow.AddHours(1), Version = 1 });
        await db.SaveChangesAsync();
        var health = await monitor.ReadAsync(CancellationToken.None);
        Assert.Equal(2, health.Count);
        Assert.Equal(1, health.FutureCount);
        Assert.InRange(health.OldestAgeSeconds, 1199, 1260);
        Assert.True(health.RequiresAttention(TimeSpan.FromMinutes(10)));

        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("EXEC dbo.usp_GetProviderCheckpointHealth", connection);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.Equal(3, reader.FieldCount);
        Assert.Equal("checkpoint_count", reader.GetName(0));
        Assert.Equal("future_count", reader.GetName(1));
        Assert.Equal("oldest_age_seconds", reader.GetName(2));
    }
}
