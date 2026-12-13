namespace Identity.Infrastructure.Persistence.Database;

/// <summary>Checks connectivity to the configured application database.</summary>
public interface IDatabaseConnectivity
{
    /// <summary>Checks whether the database can be reached.</summary>
    /// <param name="cancellationToken">The token used to cancel the connectivity probe.</param>
    /// <returns>Whether the configured database can be reached.</returns>
    Task<bool> CanConnectAsync(CancellationToken cancellationToken);
}
