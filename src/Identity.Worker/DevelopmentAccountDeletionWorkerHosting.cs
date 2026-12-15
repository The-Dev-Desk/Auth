using Identity.Application.Features.Users.Deletion;
using Identity.Application.Identity;
using Identity.Auth0;
using Identity.Infrastructure.Persistence.Users.Deletion;
using Identity.Infrastructure.Persistence.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Worker;

internal static class DevelopmentAccountDeletionWorkerHosting
{
    internal static async Task<bool> ConfigureAsync(HostApplicationBuilder builder, DevelopmentDeletionEnrollment enrollment,
        DevelopmentDeletionRuntime? runtime, CancellationToken cancellationToken)
    {
        if (!builder.Configuration.GetValue<bool>("Worker:AccountDeletionEnabled"))
            return false;
        if (!builder.Environment.IsDevelopment() || !enrollment.IsEnrolled || runtime is null)
            throw new InvalidOperationException("Account deletion requires an enrolled Development worker.");
        string Required(string key) => !string.IsNullOrWhiteSpace(builder.Configuration[key])
            ? builder.Configuration[key]! : throw new InvalidOperationException($"{key} is required for account deletion.");
        var connections = new DevelopmentAccountDeletionConnections(
            Required("ConnectionStrings:IdentityAccountDeletion"),
            Required("ConnectionStrings:IdentityAccountRecovery"),
            Required("ConnectionStrings:IdentityOrganizationRecovery"), enrollment.JournalPath);
        await connections.VerifyMutationTargetAsync(runtime, cancellationToken);
        var settings = new Auth0Settings(Required("Worker:Auth0Issuer"), Required("Worker:Auth0ClientId"),
            Required("Worker:Auth0ClientSecret"), builder.Configuration["Worker:Auth0ManagementIssuer"]);
        var gate = new DevelopmentAccountDeletionGate(runtime, enrollment, settings.Issuer);
        Auth0IdentityProvider? deletionProvider = null;
        builder.Services.AddSingleton<IDevelopmentAccountDeletionGate>(_ => gate);
        builder.Services.AddSingleton<IIdentityDeletionProvider>(_ => deletionProvider = new Auth0IdentityProvider(settings));
        builder.Services.AddDevelopmentAccountDeletionPersistence(builder.Environment, connections);
        builder.Services.AddHostedService(provider =>
        {
            var actual = provider.GetRequiredService<IIdentityDeletionProvider>();
            if (deletionProvider is null || !ReferenceEquals(actual, deletionProvider))
                throw new InvalidOperationException("The account deletion worker requires the configured Auth0 provider.");
            return Create(provider, gate, deletionProvider);
        });
        return true;
    }

    internal static DevelopmentAccountDeletionRetryWorker Create(IServiceProvider services, DevelopmentAccountDeletionGate gate, Auth0IdentityProvider configuredProvider)
    {
        if (!ReferenceEquals(services.GetRequiredService<IIdentityDeletionProvider>(), configuredProvider))
            throw new InvalidOperationException("The account deletion worker requires the configured Auth0 provider.");
        DevelopmentAccountDeletionGate.WorkerLease? lease = null;
        return new DevelopmentAccountDeletionRetryWorker(services.GetRequiredService<IServiceScopeFactory>(), gate,
            services.GetRequiredService<IHostApplicationLifetime>(),
            services.GetRequiredService<ILogger<DevelopmentAccountDeletionRetryWorker>>(),
            1, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5),
            () => lease = gate.AcquireWorkerLease(), gate.RenewWorkerLease, () => lease?.Dispose());
    }
}
