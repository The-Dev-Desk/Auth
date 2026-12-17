using System.Security.Cryptography;
using System.Text;
using Identity.Auth0;
using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.ProviderLogs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace Identity.IntegrationTests.Persistence;

/// <summary>Verifies renamed locks continue to synchronize with legacy database clients.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseLockCompatibilityTests(DatabaseFixture fixture)
{
    /// <summary>Both core mutation entry points acquire legacy and renamed transaction locks.</summary>
    /// <param name="useProcedure">Whether to use the database procedure instead of the application lock.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoreMutationAcquiresBothLocks(bool useProcedure)
    {
        await using var db = fixture.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (useProcedure)
            await db.Database.ExecuteSqlRawAsync("EXEC dbo.usp_LockCore");
        else
            await CoreLock.AcquireAsync(db, CancellationToken.None);

        Assert.Equal("Exclusive", await LockModeAsync(db, "Auth.Database.Core"));
        Assert.Equal("Exclusive", await LockModeAsync(db, "Identity.Database.Core"));
    }

    /// <summary>Provider checkpoints acquire both issuer-specific transaction locks.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ProviderCheckpointAcquiresBothLocks()
    {
        var issuer = $"https://issuer-{Guid.NewGuid():N}.example.invalid/";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(issuer)));
        await using var db = fixture.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var store = new ProviderLogStore(db, TimeProvider.System, new Auth0ProviderLogUrlValidator());
        await store.LockCheckpointAsync(issuer, CancellationToken.None);

        Assert.Equal("Exclusive", await LockModeAsync(db, "Auth.ProviderLog." + hash));
        Assert.Equal("Exclusive", await LockModeAsync(db, "Identity.ProviderLog." + hash));
    }

    private static async Task<string?> LockModeAsync(IdentityDbContext db, string resource)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = "SELECT APPLOCK_MODE('public', @resource, 'Transaction')";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@resource";
        parameter.Value = resource;
        command.Parameters.Add(parameter);
        return (string?)await command.ExecuteScalarAsync();
    }
}
