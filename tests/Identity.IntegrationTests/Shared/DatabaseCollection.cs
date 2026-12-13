using Xunit;

namespace Identity.IntegrationTests.Shared;

/// <summary>Shares the database fixture and serializes tests that use the database collection.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    /// <summary>The xUnit collection name used by database integration tests.</summary>
    public const string Name = "Database integration";
}
