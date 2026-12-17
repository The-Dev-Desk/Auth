using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Operations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Operations;

/// <summary>Integration tests for database health monitors and protected catalog data.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseMonitorTests(DatabaseFixture fixture)
{
    /// <summary>Rejects update and delete statements for each protected authorization catalog table.</summary>
    /// <param name="table">The catalog table whose mutation protection is checked.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("Roles")]
    [InlineData("Permissions")]
    [InlineData("RolePermissions")]
    public async Task AuthorizationCatalogRejectsUpdatesAndDeletes(string table)
    {
        await using var db = fixture.CreateContext();
        var column = table == "RolePermissions" ? "RoleId" : "Code";
        foreach (var statement in new[] { $"UPDATE dbo.{table} SET {column} = {column} WHERE 1 = 0", $"DELETE FROM dbo.{table} WHERE 1 = 0" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(statement));
            Assert.Equal(51010, error.Number);
        }
    }

    /// <summary>Detects disabled or modified audit triggers and rejects direct audit mutation.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuditMonitorDetectsDisabledOrModifiedTriggerAndMutationIsRejected()
    {
        await using var db = fixture.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var monitor = new AuditHealthMonitorStore(db);
        var healthy = await monitor.ReadAsync(CancellationToken.None);
        Assert.True(healthy.AppendOnlyTriggerActive);
        Assert.True(healthy.AppendOnlyFunctionIntact);
        Assert.True(healthy.TotalBytes >= 0);
        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync("UPDATE dbo.AuditRecords SET Action = Action WHERE 1 = 0"));
        Assert.Equal(51009, error.Number);
        await db.Database.ExecuteSqlRawAsync("DISABLE TRIGGER dbo.TR_AuditRecords_AppendOnly ON dbo.AuditRecords");
        Assert.True((await monitor.ReadAsync(CancellationToken.None)).RequiresAttention);
        await db.Database.ExecuteSqlRawAsync("ENABLE TRIGGER dbo.TR_AuditRecords_AppendOnly ON dbo.AuditRecords");
        await db.Database.ExecuteSqlRawAsync("EXEC(N'ALTER TRIGGER dbo.TR_AuditRecords_AppendOnly ON dbo.AuditRecords INSTEAD OF UPDATE, DELETE AS BEGIN SET NOCOUNT ON; END')");
        var modified = await monitor.ReadAsync(CancellationToken.None);
        Assert.True(modified.AppendOnlyTriggerActive);
        Assert.False(modified.AppendOnlyFunctionIntact);
        await transaction.RollbackAsync();
    }

    /// <summary>Returns queue and provider-checkpoint health aggregates from the database.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task QueueAndCheckpointMonitorsReturnAggregates()
    {
        await using var db = fixture.CreateContext();
        var queue = Assert.Single(await new OperationalMonitorStore(db).ReadAsync(CancellationToken.None));
        Assert.Equal("invitation", queue.Queue);
        Assert.True(queue.Due >= 0);
        Assert.True(queue.DeadLettered >= 0);
        var issuer = $"https://checkpoint-{Guid.NewGuid():N}.example.invalid/";
        db.Add(new ProviderCheckpoint { Issuer = issuer, NextUrl = issuer + "api/v2/logs?from=start&take=100", UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(10) });
        await db.SaveChangesAsync();
        var checkpoints = await new ProviderCheckpointMonitorStore(db).ReadAsync(CancellationToken.None);
        Assert.True(checkpoints.Count >= 1);
        Assert.True(checkpoints.FutureCount >= 1);
    }
}
