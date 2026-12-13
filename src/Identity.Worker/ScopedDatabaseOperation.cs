using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Identity.Worker;

/// <summary>Runs database work in a disposable dependency-injection scope and handles transient database failures.</summary>
internal static class ScopedDatabaseOperation
{
    /// <summary>Executes an operation in an asynchronous scope and logs recognized database failures.</summary>
    /// <param name="scopeFactory">Creates the scope used to resolve operation dependencies.</param>
    /// <param name="logger">The logger used to report recognized failures.</param>
    /// <param name="operation">A descriptive name for the operation.</param>
    /// <param name="execute">The asynchronous operation to run with the scoped service provider.</param>
    /// <returns><see langword="true"/> if the operation completed; otherwise, <see langword="false"/>.</returns>
    public static async Task<bool> RunAsync(IServiceScopeFactory scopeFactory, ILogger logger, string operation,
        Func<IServiceProvider, Task> execute)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await execute(scope.ServiceProvider);
            return true;
        }
        catch (SqlException exception)
        {
            logger.LogError("{Operation} failed with SQL error {ErrorNumber}.", operation, exception.Number);
            return false;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException databaseError)
        {
            logger.LogError("{Operation} failed with SQL error {ErrorNumber}.", operation, databaseError.Number);
            return false;
        }
        catch (TimeoutException)
        {
            logger.LogError("{Operation} timed out.", operation);
            return false;
        }
    }
}
