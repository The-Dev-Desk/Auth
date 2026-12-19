using Azure;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure.Images;

/// <summary>Processes bounded image recovery pages without allowing one failed item to block the rest.</summary>
/// <param name="pending">The durable pending-operation queue.</param>
/// <param name="recovery">The leased image recovery operation.</param>
/// <param name="logger">The recovery logger.</param>
internal sealed class ImageRecoverySweep(IImagePendingQueue pending, ImageRecovery recovery, ILogger<ImageRecoverySweep> logger)
{
    /// <summary>Processes one page and returns the next cursor, or null when the sweep is complete.</summary>
    /// <param name="after">The last operation processed in the preceding page.</param>
    /// <param name="limit">The maximum operations to attempt, from one to one hundred.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The cursor for the next page, or null to start a new sweep.</returns>
    internal async Task<ImageOperation?> RunPageAsync(ImageOperation? after, int limit, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(limit));
        var operations = await pending.ListAsync(after, limit, cancellationToken);
        foreach (var operation in operations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await recovery.ApplyAsync(operation, cancellationToken);
            }
            catch (Exception exception) when (exception is RequestFailedException or SqlException or IOException or
                TimeoutException or InvalidOperationException)
            {
                logger.LogWarning(exception, "Image recovery failed for operation {OperationId}; it will be checked again.", operation.OperationId);
            }
        }
        return operations.Count < limit ? null : operations[^1];
    }
}
