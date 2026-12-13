using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Concurrency;

/// <summary>Serializes foundational database mutations with an exclusive application lock.</summary>
internal static class CoreLock
{
    /// <summary>Acquires the core application lock for the current transaction with a thirty-second timeout.</summary>
    /// <param name="db">The database context with an active transaction.</param>
    /// <param name="cancellationToken">The token used to cancel lock acquisition.</param>
    /// <returns>The SQL command's affected-row count.</returns>
    public static Task<int> AcquireAsync(IdentityDbContext db, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("The core mutation lock requires an active transaction.");

        // Keep the legacy lock first so older instances and already-installed procedures still serialize.
        return db.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'Auth.Database.Core',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000, @DbPrincipal = 'public';
            IF @result < 0 THROW 51000, 'Could not acquire the foundation mutation lock.', 1;
            EXEC @result = sys.sp_getapplock @Resource = N'Identity.Database.Core',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000, @DbPrincipal = 'public';
            IF @result < 0 THROW 51000, 'Could not acquire the foundation mutation lock.', 1;
            """, cancellationToken);
    }
}
