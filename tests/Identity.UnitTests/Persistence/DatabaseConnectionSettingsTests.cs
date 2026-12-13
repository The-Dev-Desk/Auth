using Identity.Infrastructure.Persistence;
using Xunit;

namespace Identity.UnitTests.Persistence;

/// <summary>Verifies database connection security and provider identity configuration.</summary>
public sealed class DatabaseConnectionSettingsTests
{
    /// <summary>Checks production accepts encrypted connections with certificate validation.</summary>
    /// <param name="connection">The secure connection string to validate.</param>
    [Theory]
    [InlineData("Server=database.example.invalid;Database=identity;Encrypt=True;TrustServerCertificate=False")]
    [InlineData("Server=database.example.invalid;Database=identity;Encrypt=Strict")]
    public void ProductionAcceptsEncryptedValidatedConnections(string connection) =>
        Assert.NotNull(DatabaseConnectionSettings.Validate(connection, true));

    /// <summary>Checks production rejects incomplete or unverified connections.</summary>
    /// <param name="connection">The unsafe or incomplete connection string.</param>
    [Theory]
    [InlineData("Server=database.example.invalid;Database=identity;Encrypt=False")]
    [InlineData("Server=database.example.invalid;Database=identity;Encrypt=True;TrustServerCertificate=True")]
    [InlineData("Server=database.example.invalid;Encrypt=True")]
    [InlineData("Database=identity;Encrypt=True")]
    public void ProductionRejectsUnverifiedOrIncompleteConnections(string connection) =>
        Assert.Throws<InvalidOperationException>(() => DatabaseConnectionSettings.Validate(connection, true));

    /// <summary>Checks provider and worker connections target the same database with distinct identities.</summary>
    [Fact]
    public void ProviderConnectionsRequireTheSameDatabaseAndDistinctExplicitIdentities()
    {
        const string worker = "Server=database.example.invalid;Database=identity;User ID=worker;Password=secret;Encrypt=True";
        const string provider = "Server=database.example.invalid;Database=identity;User ID=provider;Password=secret;Encrypt=True";
        ProviderDatabaseConnectionSettings.Validate(worker, provider, true);
        Assert.Throws<InvalidOperationException>(() => ProviderDatabaseConnectionSettings.Validate(worker, worker, true));
        Assert.Throws<InvalidOperationException>(() => ProviderDatabaseConnectionSettings.Validate(worker, provider.Replace("Database=identity", "Database=other"), true));
        ProviderDatabaseConnectionSettings.Validate("Server=db;Database=identity;Authentication=Active Directory Managed Identity;Encrypt=True",
            "Server=db;Database=identity;Authentication=Active Directory Managed Identity;User ID=client-id;Encrypt=True", true);
        Assert.Throws<InvalidOperationException>(() => ProviderDatabaseConnectionSettings.Validate(
            "Server=db;Database=identity;Authentication=Active Directory Default;Encrypt=True",
            "Server=db;Database=identity;Authentication=Active Directory Default;Encrypt=True", true));
    }

    /// <summary>Checks provider connections must be distinct, secure, and target the worker database.</summary>
    /// <param name="provider">The invalid provider connection string.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Server=database.example.invalid;Database=identity;User ID=worker;Encrypt=True")]
    [InlineData("Server=other.example.invalid;Database=identity;User ID=provider;Encrypt=True")]
    [InlineData("Server=database.example.invalid,1444;Database=identity;User ID=provider;Encrypt=True")]
    [InlineData("Server=database.example.invalid;Database=other;User ID=provider;Encrypt=True")]
    [InlineData("Server=database.example.invalid;Database=identity;User ID=provider;Encrypt=False")]
    public void ProviderConnectionMustBeDistinctAndSecure(string? provider)
    {
        const string worker = "Server=database.example.invalid;Database=identity;User ID=worker;Encrypt=True";
        Assert.Throws<InvalidOperationException>(() => ProviderDatabaseConnectionSettings.Validate(worker, provider, true));
    }

    /// <summary>Checks invalid connection errors do not expose connection contents.</summary>
    [Fact]
    public void InvalidConnectionDoesNotExposeItsContents()
    {
        var error = Assert.Throws<InvalidOperationException>(() => DatabaseConnectionSettings.Validate("invalid=secret", true));
        Assert.DoesNotContain("secret", error.Message);
    }
}
