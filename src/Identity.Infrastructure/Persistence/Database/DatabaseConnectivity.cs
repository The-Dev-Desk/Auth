using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Database;

/// <summary>Checks connectivity to the application database.</summary>
/// <param name="db">The database context used for the connectivity probe.</param>
internal sealed class DatabaseConnectivity(IdentityDbContext db) : IDatabaseConnectivity
{
    /// <inheritdoc />
    public async Task<bool> CanConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken);
        }
        catch (SqlException)
        {
            return false;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
