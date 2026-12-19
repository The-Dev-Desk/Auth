using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure.Images;

/// <summary>Continuously retries durably staged image mutations in bounded pages.</summary>
/// <param name="scopes">The factory for independent database scopes.</param>
/// <param name="blobs">The private image blob store.</param>
/// <param name="container">The private image container.</param>
/// <param name="loggerFactory">The logger factory for recovery operations.</param>
/// <param name="logger">The recovery host logger.</param>
internal sealed class ImageRecoveryHostedService(
    IServiceScopeFactory scopes, ImageBlobStore blobs, BlobContainerClient container,
    ILoggerFactory loggerFactory, ILogger<ImageRecoveryHostedService> logger)
    : BackgroundService
{
    /// <inheritdoc />
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        var properties = (await container.GetPropertiesAsync(cancellationToken: cancellationToken)).Value;
        if (properties.PublicAccess != PublicAccessType.None)
            throw new InvalidOperationException("The image container must not allow public access.");
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new SqlCommand("""
                SELECT HAS_PERMS_BY_NAME(N'dbo.usp_StageUserImage', N'OBJECT', N'EXECUTE'),
                    HAS_PERMS_BY_NAME(N'dbo.usp_StageOrganizationImage', N'OBJECT', N'EXECUTE'),
                    HAS_PERMS_BY_NAME(N'dbo.usp_CheckImageAccess', N'OBJECT', N'EXECUTE'),
                    HAS_PERMS_BY_NAME(N'dbo.usp_ReadPendingImage', N'OBJECT', N'EXECUTE'),
                    HAS_PERMS_BY_NAME(N'dbo.usp_CompleteImage', N'OBJECT', N'EXECUTE'),
                    HAS_PERMS_BY_NAME(N'dbo.usp_ListPendingImages', N'OBJECT', N'EXECUTE');
                """, (SqlConnection)db.Database.GetDbConnection());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Image storage SQL permissions could not be verified.");
            for (var index = 0; index < 6; index++)
                if (reader.IsDBNull(index) || reader.GetInt32(index) != 1)
                    throw new InvalidOperationException("The image storage SQL principal lacks required permissions.");
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
        var probe = container.GetBlobClient($"_health/{Guid.NewGuid():N}");
        await probe.UploadAsync(BinaryData.FromBytes(ReadOnlyMemory<byte>.Empty), new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }
        }, cancellationToken);
        var lease = probe.GetBlobLeaseClient();
        var leased = false;
        try
        {
            await lease.AcquireAsync(TimeSpan.FromSeconds(15), cancellationToken: cancellationToken);
            leased = true;
        }
        finally
        {
            if (leased)
                await lease.ReleaseAsync(cancellationToken: CancellationToken.None);
            await probe.DeleteIfExistsAsync(cancellationToken: CancellationToken.None);
        }
        await base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ImageOperation? cursor = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var pending = scope.ServiceProvider.GetRequiredService<SqlImagePendingStore>();
                var sweep = new ImageRecoverySweep(pending, new ImageRecovery(pending, blobs),
                    loggerFactory.CreateLogger<ImageRecoverySweep>());
                cursor = await sweep.RunPageAsync(cursor, 100, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception) when (exception is RequestFailedException or SqlException or IOException or
                TimeoutException or InvalidOperationException)
            {
                logger.LogError(exception, "Image recovery sweep failed and will be retried.");
                cursor = null;
            }
            await Task.Delay(cursor is null ? TimeSpan.FromSeconds(10) : TimeSpan.FromMilliseconds(100), stoppingToken);
        }
    }
}
