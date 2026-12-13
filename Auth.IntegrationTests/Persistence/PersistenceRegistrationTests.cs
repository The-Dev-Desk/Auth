using Auth.Application.Features.Invitations;
using Auth.Application.Features.Invitations.Create;
using Auth.Application.Features.Invitations.Delivery;
using Auth.Application.Operations;
using Auth.Application.ProviderLogs;
using Auth.Auth0;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Persistence.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Auth.IntegrationTests.Persistence;

/// <summary>Tests dependency-injection registration for API, worker, and provider persistence services.</summary>
public sealed class PersistenceRegistrationTests
{
    private const string WorkerConnection = "Server=localhost;Database=auth;User ID=worker;TrustServerCertificate=True";
    private const string ProviderConnection = "Server=localhost;Database=auth;User ID=provider;TrustServerCertificate=True";

    /// <summary>Registers invitation services conditionally and gives readers scoped lifetimes.</summary>
    [Fact]
    public void ApiRegistrationGatesInvitationsAndUsesScopedReaders()
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddApiDatabase(WorkerConnection);
        using (var withoutInvitations = services.BuildServiceProvider())
        using (var scope = withoutInvitations.CreateScope())
            Assert.Null(scope.ServiceProvider.GetService<IInvitationReader>());

        services.AddInvitationDatabase();
        using var provider = services.BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var reader = first.ServiceProvider.GetRequiredService<IInvitationReader>();
        Assert.Same(reader, first.ServiceProvider.GetRequiredService<IInvitationReader>());
        Assert.NotSame(reader, second.ServiceProvider.GetRequiredService<IInvitationReader>());
        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IInvitationCreationStore));
    }

    /// <summary>Keeps worker and provider-log contexts separately configured and scoped.</summary>
    [Fact]
    public void WorkerAndProviderLogContextsRemainSeparateAndScoped()
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IProviderLogUrlValidator, Auth0ProviderLogUrlValidator>();
        services.AddWorkerDatabase(WorkerConnection);
        services.AddProviderLogDatabase(ProviderConnection);
        using var provider = services.BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var worker = first.ServiceProvider.GetRequiredService<AuthDbContext>();
        var logs = first.ServiceProvider.GetRequiredKeyedService<AuthDbContext>("provider-log");
        Assert.NotSame(worker, logs);
        Assert.Same(worker, first.ServiceProvider.GetRequiredService<AuthDbContext>());
        Assert.Same(logs, first.ServiceProvider.GetRequiredKeyedService<AuthDbContext>("provider-log"));
        Assert.NotSame(worker, second.ServiceProvider.GetRequiredService<AuthDbContext>());
        Assert.NotSame(logs, second.ServiceProvider.GetRequiredKeyedService<AuthDbContext>("provider-log"));
        var workerSettings = new SqlConnectionStringBuilder(worker.Database.GetConnectionString());
        var logSettings = new SqlConnectionStringBuilder(logs.Database.GetConnectionString());
        Assert.Equal("worker", workerSettings.UserID);
        Assert.Equal("provider", logSettings.UserID);
        Assert.Equal(workerSettings.DataSource, logSettings.DataSource);
        Assert.Equal(workerSettings.InitialCatalog, logSettings.InitialCatalog);
        Assert.NotNull(first.ServiceProvider.GetRequiredService<IInvitationDeliveryStore>());
        Assert.NotNull(first.ServiceProvider.GetRequiredService<IOperationalCleanupStore>());
        Assert.NotNull(first.ServiceProvider.GetRequiredService<IProviderLogStore>());
    }
}
