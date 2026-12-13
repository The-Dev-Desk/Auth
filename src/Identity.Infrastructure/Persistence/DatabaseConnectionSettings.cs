using Microsoft.Data.SqlClient;

namespace Identity.Infrastructure.Persistence;

/// <summary>Validates application database connection settings.</summary>
public static class DatabaseConnectionSettings
{
    /// <summary>Requires an explicit database endpoint and, outside development, verified encryption.</summary>
    /// <param name="connectionString">The SQL Server connection string to validate.</param>
    /// <param name="requireVerifiedTls">Whether encryption and certificate validation are required.</param>
    /// <returns>The parsed, validated connection settings.</returns>
    public static SqlConnectionStringBuilder Validate(string? connectionString, bool requireVerifiedTls)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("The database connection must be configured.");

        SqlConnectionStringBuilder connection;

        try
        {
            connection = new SqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("The database connection string is invalid.");
        }

        if (string.IsNullOrWhiteSpace(connection.DataSource) || string.IsNullOrWhiteSpace(connection.InitialCatalog))
            throw new InvalidOperationException("The database connection must specify a server and database.");

        if (requireVerifiedTls && (connection.Encrypt == SqlConnectionEncryptOption.Optional || connection.TrustServerCertificate))
            throw new InvalidOperationException("The database connection requires encryption and certificate validation.");

        return connection;
    }
}
