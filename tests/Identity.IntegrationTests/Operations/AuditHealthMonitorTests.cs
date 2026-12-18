using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Operations;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Operations;

/// <summary>Integration tests for audit append-only health monitoring.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
public sealed class AuditHealthMonitorTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Detects missing, disabled, or altered append-only triggers while preserving audit records.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DetectsDisabledMissingAndIncorrectlyDefinedTriggerWithoutChangingAuditRecords()
    {
        await using var db = fixture.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.AuditRecords.Add(new AuditRecord
        {
            Id = Guid.NewGuid(),
            ActorType = "system",
            ActorId = "test",
            Action = "test",
            TargetType = "test",
            TargetId = "test",
            OccurredAt = DateTimeOffset.UtcNow,
            CorrelationId = "test"
        });
        await db.SaveChangesAsync();
        var monitor = new AuditHealthMonitorStore(db);
        var healthy = await monitor.ReadAsync(CancellationToken.None);
        Assert.True(healthy.AppendOnlyTriggerActive);
        Assert.True(healthy.AppendOnlyFunctionIntact);
        Assert.False(healthy.RequiresAttention);
        Assert.True(healthy.TotalBytes > 0);

        async Task Execute(string sql)
        {
            await db.Database.ExecuteSqlRawAsync(sql);
        }
        await Execute("DISABLE TRIGGER dbo.TR_AuditRecords_AppendOnly ON dbo.AuditRecords");
        Assert.True((await monitor.ReadAsync(CancellationToken.None)).RequiresAttention);
        await Execute("ENABLE TRIGGER dbo.TR_AuditRecords_AppendOnly ON dbo.AuditRecords");
        Assert.False((await monitor.ReadAsync(CancellationToken.None)).RequiresAttention);
        await Execute("EXEC(N'ALTER TRIGGER dbo.TR_AuditRecords_AppendOnly ON dbo.AuditRecords INSTEAD OF UPDATE, DELETE AS BEGIN SET NOCOUNT ON; END')");
        var modifiedFunction = await monitor.ReadAsync(CancellationToken.None);
        Assert.True(modifiedFunction.AppendOnlyTriggerActive);
        Assert.False(modifiedFunction.AppendOnlyFunctionIntact);
        Assert.True(modifiedFunction.RequiresAttention);
        await Execute("DROP TRIGGER dbo.TR_AuditRecords_AppendOnly");
        Assert.True((await monitor.ReadAsync(CancellationToken.None)).RequiresAttention);
        await Execute("EXEC(N'CREATE TRIGGER dbo.TR_AuditRecords_AppendOnly ON dbo.AuditRecords INSTEAD OF UPDATE AS BEGIN SET NOCOUNT ON; END')");
        Assert.True((await monitor.ReadAsync(CancellationToken.None)).RequiresAttention);
        await Execute("EXEC sp_rename 'dbo.AuditRecords', 'audit_records_test_missing'");
        var missing = await monitor.ReadAsync(CancellationToken.None);
        Assert.False(missing.AppendOnlyTriggerActive);
        Assert.Null(missing.TotalBytes);
        Assert.True(missing.RequiresAttention);
        await transaction.RollbackAsync();
    }
}
