using Microsoft.Data.SqlClient;

namespace Identity.Infrastructure.Persistence;

/// <summary>Validates separated provider-log and worker database identities.</summary>
public static class ProviderDatabaseConnectionSettings
{
    /// <summary>Ensures both connections target the same database with distinct explicit identities.</summary>
    /// <param name="workerConnectionString">The worker database connection string.</param>
    /// <param name="providerConnectionString">The separately authorized provider-log connection string.</param>
    /// <param name="requireVerifiedTls">Whether both connections must use verified encryption.</param>
    public static void Validate(string? workerConnectionString, string? providerConnectionString, bool requireVerifiedTls)
    {
        var worker = DatabaseConnectionSettings.Validate(workerConnectionString, requireVerifiedTls);
        var provider = DatabaseConnectionSettings.Validate(providerConnectionString, requireVerifiedTls);
        if (!string.Equals(worker.DataSource, provider.DataSource, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(worker.InitialCatalog, provider.InitialCatalog, StringComparison.Ordinal))
            throw new InvalidOperationException("The provider log connection must use the same configured database endpoint as the worker.");

        var workerIdentity = Identity(worker);
        var providerIdentity = Identity(provider);
        if (string.Equals(workerIdentity, providerIdentity, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The provider log connection requires a separate database identity.");
    }

    private static string Identity(SqlConnectionStringBuilder connection)
    {
        if (connection.IntegratedSecurity)
            throw new InvalidOperationException("Provider log separation requires explicit database identities.");

        if (connection.Authentication is SqlAuthenticationMethod.ActiveDirectoryManagedIdentity or SqlAuthenticationMethod.ActiveDirectoryMSI)
            return "managed-identity:" + (string.IsNullOrWhiteSpace(connection.UserID) ? "system-assigned" : connection.UserID);

        if ((connection.Authentication is SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword or SqlAuthenticationMethod.ActiveDirectoryPassword) &&
            !string.IsNullOrWhiteSpace(connection.UserID))
            return "user:" + connection.UserID;

        throw new InvalidOperationException("Provider log separation requires SQL users or explicitly identified managed identities.");
    }
}
