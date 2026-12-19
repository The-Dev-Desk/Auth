using Azure.Storage.Blobs;
using Identity.Infrastructure.Persistence.Operations;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Worker;

/// <summary>Runs a bounded, explicitly enabled local-development organization purge.</summary>
/// <param name="runtime">The verified development deletion runtime.</param>
/// <param name="mutationConnection">The organization deletion connection string.</param>
/// <param name="batchSize">The maximum number of organizations per batch.</param>
/// <param name="interval">The delay between purge batches.</param>
/// <param name="logger">The worker logger.</param>
/// <param name="imageContainer">The image container when image storage is enabled.</param>
internal sealed class DevelopmentOrganizationPurgeWorker(
    DevelopmentDeletionRuntime runtime, string mutationConnection, int batchSize, TimeSpan interval,
    ILogger<DevelopmentOrganizationPurgeWorker> logger, BlobContainerClient? imageContainer = null) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RunBatchAsync(stoppingToken);
        using var lease = await runtime.AcquireOrganizationPurgeLeaseAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(interval, stoppingToken);
            await RunBatchAsync(stoppingToken);
        }
    }

    private async Task RunBatchAsync(CancellationToken stoppingToken)
    {
        var deleted = await runtime.PurgeBatchAsync(mutationConnection, batchSize, TimeProvider.System, stoppingToken, imageContainer);
        if (deleted > 0)
            logger.LogInformation("Purged {Count} eligible archived organizations.", deleted);
    }
}
