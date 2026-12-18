using System.Data.Common;
using Identity.Application.Features.Users.Deletion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure.Persistence.Users.Deletion;

/// <summary>Bounded retry loop for an explicitly guarded local Development worker.</summary>
/// <remarks>
/// The host must hold restore exclusion and an independently verifiable live-worker lease.
/// Loss of the gate or a failed batch stops the host; no provider identifiers are logged.
/// </remarks>
public sealed class DevelopmentAccountDeletionRetryWorker : BackgroundService
{
    private readonly IServiceScopeFactory scopes;
    private readonly IDevelopmentAccountDeletionGate gate;
    private readonly IHostApplicationLifetime lifetime;
    private readonly ILogger<DevelopmentAccountDeletionRetryWorker> logger;
    private readonly int batchSize;
    private readonly TimeSpan perRequestTimeout;
    private readonly TimeSpan pollInterval;
    private readonly Action? onStart;
    private readonly Action? onProgress;
    private readonly Action? onStop;

    /// <summary>Creates an unscheduled retry loop. Registration and the worker lease are the host's responsibility.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="scopes">The service scope factory.</param>
    /// <param name="gate">The guarded deletion and recovery gate.</param>
    /// <param name="lifetime">The host application lifetime.</param>
    /// <param name="batchSize">The maximum number of requests per batch.</param>
    /// <param name="perRequestTimeout">The timeout for each deletion request.</param>
    /// <param name="pollInterval">The delay between recovery scans.</param>
    /// <param name="onStart">An optional callback invoked when the worker starts.</param>
    /// <param name="onProgress">An optional callback invoked as the worker progresses.</param>
    /// <param name="onStop">An optional callback invoked when the worker stops.</param>
    public DevelopmentAccountDeletionRetryWorker(IServiceScopeFactory scopes, IDevelopmentAccountDeletionGate gate,
        IHostApplicationLifetime lifetime, ILogger<DevelopmentAccountDeletionRetryWorker> logger,
        int batchSize, TimeSpan perRequestTimeout, TimeSpan pollInterval,
        Action? onStart = null, Action? onProgress = null, Action? onStop = null)
    {
        this.scopes = scopes ?? throw new ArgumentNullException(nameof(scopes));
        this.gate = gate ?? throw new ArgumentNullException(nameof(gate));
        this.lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        if (batchSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(batchSize));
        if (perRequestTimeout < TimeSpan.FromSeconds(1) || perRequestTimeout > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(perRequestTimeout));
        if (pollInterval < TimeSpan.FromSeconds(1) || pollInterval > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(pollInterval));
        this.batchSize = batchSize;
        this.perRequestTimeout = perRequestTimeout;
        this.pollInterval = pollInterval;
        this.onStart = onStart;
        this.onProgress = onProgress;
        this.onStop = onStop;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, gate.RevocationToken);
        Guid? cursor = null;
        var failed = false;
        try
        {
            onStart?.Invoke();
            while (true)
            {
                linked.Token.ThrowIfCancellationRequested();
                onProgress?.Invoke();
                if (!gate.IsGuardActive || !gate.IsRetryWorkerActive || !gate.CanRunRecovery)
                    throw new InvalidOperationException("The account deletion worker lost its safety gate.");
                DevelopmentAccountDeletionBatch batch;
                await using (var scope = scopes.CreateAsyncScope())
                {
                    var recovery = scope.ServiceProvider.GetRequiredService<IDevelopmentAccountDeletionRecovery>();
                    batch = await recovery.ProcessBatchAsync(cursor, batchSize, perRequestTimeout, linked.Token);
                }
                if (batch.Failed != 0)
                    throw new InvalidOperationException("An account deletion retry failed.");
                cursor = batch.NextCursor;
                if (cursor is null)
                    await Task.Delay(pollInterval, linked.Token);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            failed = true;
        }
        catch (InvalidOperationException)
        {
            failed = true;
        }
        catch (DbException)
        {
            failed = true;
        }
        catch (IOException)
        {
            failed = true;
        }
        catch (InvalidDataException)
        {
            failed = true;
        }
        catch (UnauthorizedAccessException)
        {
            failed = true;
        }
        catch (FormatException)
        {
            failed = true;
        }
        catch (ArgumentException)
        {
            failed = true;
        }
        catch (HttpRequestException)
        {
            failed = true;
        }
        finally
        {
            onStop?.Invoke();
            if (failed)
            {
                logger.LogError("Account deletion recovery stopped; the host will shut down.");
                lifetime.StopApplication();
            }
        }
    }
}
