namespace Identity.Application.Operations;

/// <summary>Reads aggregate audit storage and safeguard health.</summary>
public interface IAuditHealthMonitor
{
    /// <summary>Reads the current audit health measurements.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The audit health measurements.</returns>
    Task<AuditHealth> ReadAsync(CancellationToken cancellationToken);
}
