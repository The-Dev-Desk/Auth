using Identity.Application.Features.Users.Deletion;
using Identity.Infrastructure.Persistence.Users.Deletion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Identity.IntegrationTests.Features.Users;

/// <summary>Verifies the unregistered retry loop fails closed.</summary>
public sealed class DevelopmentAccountDeletionWorkerTests
{
    /// <summary>A failed retry or loss of host authorization stops the worker host.</summary>
    /// <param name="failedBatch">Whether the recovery batch fails rather than authorization being revoked.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedBatchOrRevocationStopsHost(bool failedBatch)
    {
        using var services = new ServiceCollection()
            .AddSingleton<IDevelopmentAccountDeletionRecovery>(new Recovery(failedBatch))
            .BuildServiceProvider();
        using var revoked = new CancellationTokenSource();
        var gate = new Gate(revoked.Token);
        var lifetime = new Lifetime();
        using var worker = new DevelopmentAccountDeletionRetryWorker(services.GetRequiredService<IServiceScopeFactory>(),
            gate, lifetime, Microsoft.Extensions.Logging.Abstractions.NullLogger<DevelopmentAccountDeletionRetryWorker>.Instance,
            2, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        await worker.StartAsync(CancellationToken.None);
        if (!failedBatch)
            revoked.Cancel();
        await lifetime.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await worker.StopAsync(CancellationToken.None);
    }

    private sealed class Gate(CancellationToken token) : IDevelopmentAccountDeletionGate
    {
        public bool IsGuardActive => true;
        public bool IsRetryWorkerActive => true;
        public bool CanRunRecovery => true;
        public CancellationToken RevocationToken => token;
    }

    private sealed class Recovery(bool fail) : IDevelopmentAccountDeletionRecovery
    {
        /// <inheritdoc />
        public Task<DevelopmentAccountDeletionBatch> ProcessBatchAsync(Guid? afterOperationId, int limit,
            TimeSpan perRequestTimeout, CancellationToken cancellationToken) =>
            Task.FromResult(new DevelopmentAccountDeletionBatch(fail ? 1 : 0, fail ? 1 : 0, null));
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => Stopped.TrySetResult();
    }
}
