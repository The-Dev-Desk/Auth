using Identity.Api.Health;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace Identity.IntegrationTests.Persistence;

/// <summary>Tests database readiness and connectivity health-check behavior.</summary>
public sealed class DatabaseReadinessTests
{
    /// <summary>Maps connectivity success or failure to the corresponding health status.</summary>
    /// <param name="connected">Whether the database connectivity check succeeds.</param>
    /// <param name="expected">The expected health status.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(true, HealthStatus.Healthy)]
    [InlineData(false, HealthStatus.Unhealthy)]
    public async Task ReadinessMapsConnectivityResult(bool connected, HealthStatus expected)
    {
        using var cancellation = new CancellationTokenSource();
        CancellationToken observed = default;
        await using var services = new ServiceCollection()
            .AddScoped<IDatabaseConnectivity>(_ => new StubConnectivity(token =>
            {
                observed = token;
                return Task.FromResult(connected);
            }))
            .BuildServiceProvider();
        var check = new DatabaseReadinessCheck(services.GetRequiredService<IServiceScopeFactory>());

        var result = await check.CheckHealthAsync(new HealthCheckContext(), cancellation.Token);

        Assert.Equal(expected, result.Status);
        Assert.Null(result.Description);
        Assert.Null(result.Exception);
        Assert.Empty(result.Data);
        Assert.Equal(cancellation.Token, observed);
    }

    /// <summary>Maps connectivity timeouts to an unhealthy result without exposing diagnostic details.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReadinessMapsConnectivityTimeoutWithoutDiagnosticDetails()
    {
        await using var services = new ServiceCollection()
            .AddScoped<IDatabaseConnectivity>(_ => new StubConnectivity(_ => Task.FromException<bool>(new TimeoutException("timeout details"))))
            .BuildServiceProvider();
        var check = new DatabaseReadinessCheck(services.GetRequiredService<IServiceScopeFactory>());

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Null(result.Description);
        Assert.Null(result.Exception);
        Assert.Empty(result.Data);
    }

    /// <summary>Propagates unexpected connectivity failures and cancellation from the readiness check.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReadinessPropagatesUnexpectedFailureAndCancellation()
    {
        var failure = new InvalidOperationException("unexpected connectivity failure");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        foreach (var exception in new Exception[] { failure, new OperationCanceledException(cancellation.Token) })
        {
            await using var services = new ServiceCollection()
                .AddScoped<IDatabaseConnectivity>(_ => new StubConnectivity(_ => Task.FromException<bool>(exception)))
                .BuildServiceProvider();
            var check = new DatabaseReadinessCheck(services.GetRequiredService<IServiceScopeFactory>());

            var actual = await Record.ExceptionAsync(() => check.CheckHealthAsync(new HealthCheckContext(), cancellation.Token));

            Assert.Same(exception, actual);
        }
    }

    /// <summary>Preserves the SQL provider's connectivity result and the caller's cancellation token.</summary>
    /// <param name="connected">The result returned by the database provider.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SqlConnectivityPreservesProviderResultAndToken(bool connected)
    {
        using var cancellation = new CancellationTokenSource();
        CancellationToken observed = default;
        await using var fixture = new ConnectivityFixture(token =>
        {
            observed = token;
            return Task.FromResult(connected);
        });

        Assert.Equal(connected, await fixture.Connectivity.CanConnectAsync(cancellation.Token));
        Assert.Equal(cancellation.Token, observed);
    }

    /// <summary>Converts SQL connection failures to false without returning diagnostic details.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SqlConnectivityConvertsSqlFailureToFalse()
    {
        await using var connection = new SqlConnection("Server=127.0.0.1,1;Database=identity;User ID=test;Password=test;Connect Timeout=1;Encrypt=True;TrustServerCertificate=True");
        var sqlFailure = await Assert.ThrowsAsync<SqlException>(() => connection.OpenAsync());
        await using var fixture = new ConnectivityFixture(_ => Task.FromException<bool>(sqlFailure));

        Assert.False(await fixture.Connectivity.CanConnectAsync(CancellationToken.None));
        await AssertUnhealthyWithoutDiagnosticDetails(fixture.Connectivity);
    }

    /// <summary>Converts database connectivity timeouts to false without returning diagnostic details.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SqlConnectivityConvertsTimeoutToFalse()
    {
        await using var fixture = new ConnectivityFixture(_ => Task.FromException<bool>(new TimeoutException()));

        Assert.False(await fixture.Connectivity.CanConnectAsync(CancellationToken.None));
        await AssertUnhealthyWithoutDiagnosticDetails(fixture.Connectivity);
    }

    /// <summary>Propagates unexpected SQL connectivity failures and cancellation instead of masking them.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SqlConnectivityPropagatesUnexpectedFailureAndCancellation()
    {
        var failure = new InvalidOperationException("unexpected connectivity failure");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        foreach (var exception in new Exception[] { failure, new OperationCanceledException(cancellation.Token) })
        {
            await using var fixture = new ConnectivityFixture(_ => Task.FromException<bool>(exception));

            var actual = await Record.ExceptionAsync(() => fixture.Connectivity.CanConnectAsync(cancellation.Token));

            Assert.Same(exception, actual);
        }
    }

    /// <summary>Propagates cancellation that occurs while the provider connectivity check is in progress.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SqlConnectivityPropagatesCancellationDuringCheck()
    {
        using var cancellation = new CancellationTokenSource();
        await using var fixture = new ConnectivityFixture(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return true;
        });

        var check = fixture.Connectivity.CanConnectAsync(cancellation.Token);
        cancellation.Cancel();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check);
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    /// <summary>Asserts that readiness reports unhealthy without exposing failure diagnostics.</summary>
    /// <param name="connectivity">The database connectivity implementation to check.</param>
    /// <returns>A task that completes after the health result is verified.</returns>
    private static async Task AssertUnhealthyWithoutDiagnosticDetails(IDatabaseConnectivity connectivity)
    {
        await using var services = new ServiceCollection()
            .AddScoped<IDatabaseConnectivity>(_ => connectivity)
            .BuildServiceProvider();
        var check = new DatabaseReadinessCheck(services.GetRequiredService<IServiceScopeFactory>());

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Null(result.Description);
        Assert.Null(result.Exception);
        Assert.Empty(result.Data);
    }

    /// <summary>Delegates connectivity checks to a callback for readiness tests.</summary>
    /// <param name="check">The callback that produces the connectivity result.</param>
    private sealed class StubConnectivity(Func<CancellationToken, Task<bool>> check) : IDatabaseConnectivity
    {
        /// <summary>Runs the configured connectivity check.</summary>
        /// <param name="cancellationToken">The cancellation token to pass to the callback.</param>
        /// <returns>The connectivity result produced by the callback.</returns>
        public Task<bool> CanConnectAsync(CancellationToken cancellationToken) => check(cancellationToken);
    }

    /// <summary>Creates a database connectivity service backed by a controlled database-creator stub.</summary>
    private sealed class ConnectivityFixture : IAsyncDisposable
    {
        private readonly ServiceProvider services;
        private readonly IdentityDbContext db;

        /// <summary>Initializes the fixture with a delegated connectivity result.</summary>
        /// <param name="check">The callback used to emulate provider connectivity checks.</param>
        public ConnectivityFixture(Func<CancellationToken, Task<bool>> check)
        {
            services = new ServiceCollection()
                .AddEntityFrameworkSqlServer()
                .AddScoped<IDatabaseCreator>(_ => new StubDatabaseCreator(check))
                .BuildServiceProvider();
            var options = new DbContextOptionsBuilder<IdentityDbContext>()
                .UseSqlServer("Server=localhost;Database=identity;Integrated Security=True;TrustServerCertificate=True")
                .UseInternalServiceProvider(services)
                .Options;
            db = new IdentityDbContext(options);
            Connectivity = new DatabaseConnectivity(db);
        }

        /// <summary>Gets the database connectivity service under test.</summary>
        public DatabaseConnectivity Connectivity { get; }

        /// <summary>Disposes the context and service provider owned by the fixture.</summary>
        /// <returns>A task that completes when fixture resources are released.</returns>
        public async ValueTask DisposeAsync()
        {
            await db.DisposeAsync();
            await services.DisposeAsync();
        }
    }

    /// <summary>Implements only the asynchronous connection check used by the connectivity fixture.</summary>
    /// <param name="check">The callback used to emulate provider connectivity checks.</param>
    private sealed class StubDatabaseCreator(Func<CancellationToken, Task<bool>> check) : IDatabaseCreator
    {
        /// <summary>Not supported because this fixture exercises asynchronous connectivity checks only.</summary>
        /// <returns>No result is returned because this operation is unsupported.</returns>
        public bool CanConnect() => throw new NotSupportedException();
        /// <summary>Runs the configured provider connectivity check.</summary>
        /// <param name="cancellationToken">The token forwarded to the configured callback.</param>
        /// <returns>The configured asynchronous connection result.</returns>
        public Task<bool> CanConnectAsync(CancellationToken cancellationToken = default) => check(cancellationToken);
        /// <summary>Not supported because this fixture does not create databases.</summary>
        /// <returns>No result is returned because this operation is unsupported.</returns>
        public bool EnsureCreated() => throw new NotSupportedException();
        /// <summary>Not supported because this fixture does not create databases.</summary>
        /// <param name="cancellationToken">The token associated with the unsupported operation.</param>
        /// <returns>A task representing the unsupported operation.</returns>
        public Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <summary>Not supported because this fixture does not delete databases.</summary>
        /// <returns>No result is returned because this operation is unsupported.</returns>
        public bool EnsureDeleted() => throw new NotSupportedException();
        /// <summary>Not supported because this fixture does not delete databases.</summary>
        /// <param name="cancellationToken">The token associated with the unsupported operation.</param>
        /// <returns>A task representing the unsupported operation.</returns>
        public Task<bool> EnsureDeletedAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
