using Identity.Application.Features.Invitations.Delivery;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Application.Operations;
using Identity.Application.ProviderLogs;
using Identity.Auth0;
using Identity.Infrastructure.Email;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Security;
using Identity.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);
var deliveryEnabled = builder.Configuration.GetValue<bool>("Worker:InvitationDeliveryEnabled");
var maintenanceEnabled = builder.Configuration.GetValue<bool>("Worker:MaintenanceEnabled");
var monitoringEnabled = builder.Configuration.GetValue<bool>("Worker:MonitoringEnabled");
var providerLogsEnabled = builder.Configuration.GetValue<bool>("Worker:ProviderLogsEnabled");
var monitorProviderCheckpoints = builder.Configuration.GetValue<bool>("Worker:MonitorProviderCheckpoints");

if (monitorProviderCheckpoints && !monitoringEnabled)
    throw new InvalidOperationException("Worker:MonitorProviderCheckpoints requires Worker:MonitoringEnabled.");

if (deliveryEnabled || maintenanceEnabled || monitoringEnabled || providerLogsEnabled)
{
    var connectionString = builder.Configuration.GetConnectionString("Identity");
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException("ConnectionStrings:Identity must be configured when worker processing is enabled.");

    DatabaseConnectionSettings.Validate(connectionString, !builder.Environment.IsDevelopment());
    builder.Services.AddWorkerDatabase(connectionString);
}

if (providerLogsEnabled)
{
    string RequiredProvider(string key) => !string.IsNullOrWhiteSpace(builder.Configuration[key]) ? builder.Configuration[key]! :
        throw new InvalidOperationException($"{key} must be configured when provider log ingestion is enabled.");
    var settings = new Auth0Settings(RequiredProvider("Worker:Auth0Issuer"), RequiredProvider("Worker:Auth0ClientId"),
        RequiredProvider("Worker:Auth0ClientSecret"));
    var initialLogId = RequiredProvider("Worker:Auth0InitialLogId");
    var interval = builder.Configuration.GetValue("Worker:ProviderLogPollSeconds", 15);
    var ageWarning = builder.Configuration.GetValue("Worker:ProviderLogAgeWarningSeconds", 300);
    var checkpointAgeWarning = builder.Configuration.GetValue("Worker:ProviderLogCheckpointAgeWarningSeconds", 600);

    if (interval is < 5 or > 3600)
        throw new InvalidOperationException("Worker:ProviderLogPollSeconds must be between 5 and 3600.");

    if (ageWarning is < 1 or > 604800)
        throw new InvalidOperationException("Worker:ProviderLogAgeWarningSeconds must be between 1 and 604800.");

    if (checkpointAgeWarning is < 1 or > 604800)
        throw new InvalidOperationException("Worker:ProviderLogCheckpointAgeWarningSeconds must be between 1 and 604800.");

    var providerConnection = builder.Configuration.GetConnectionString("IdentityProviderLogs");
    ProviderDatabaseConnectionSettings.Validate(builder.Configuration.GetConnectionString("Identity"), providerConnection, !builder.Environment.IsDevelopment());
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<IProviderLogUrlValidator, Auth0ProviderLogUrlValidator>();
    builder.Services.AddSingleton<IProviderLogSource>(_ => new Auth0ProviderLogSource(settings, initialLogId));
    builder.Services.AddProviderLogDatabase(providerConnection!);
    builder.Services.AddSingleton(new ProviderLogWorkerOptions(TimeSpan.FromSeconds(interval), TimeSpan.FromSeconds(ageWarning), TimeSpan.FromSeconds(checkpointAgeWarning)));
    builder.Services.AddHostedService<ProviderLogWorker>();
}

if (monitoringEnabled)
{
    var interval = builder.Configuration.GetValue("Worker:MonitoringIntervalSeconds", 60);
    var warning = builder.Configuration.GetValue("Worker:OldestDueWarningSeconds", 300);
    var checkpointWarning = builder.Configuration.GetValue("Worker:ProviderLogCheckpointAgeWarningSeconds", 600);

    if (interval is < 5 or > 3600)
        throw new InvalidOperationException("Worker:MonitoringIntervalSeconds must be between 5 and 3600.");

    if (warning is < 1 or > 604800)
        throw new InvalidOperationException("Worker:OldestDueWarningSeconds must be between 1 and 604800.");

    if (monitorProviderCheckpoints && (checkpointWarning is < 1 or > 604800))
        throw new InvalidOperationException("Worker:ProviderLogCheckpointAgeWarningSeconds must be between 1 and 604800.");

    builder.Services.AddSingleton(new OperationalMonitorOptions(TimeSpan.FromSeconds(interval), TimeSpan.FromSeconds(warning),
        monitorProviderCheckpoints, TimeSpan.FromSeconds(checkpointWarning)));
    builder.Services.AddHostedService<OperationalMonitorWorker>();
}

if (maintenanceEnabled)
{
    builder.Services.AddHostedService<OperationalCleanupWorker>();
}

if (deliveryEnabled)
{
    string Required(string key) => !string.IsNullOrWhiteSpace(builder.Configuration[key]) ? builder.Configuration[key]! :
        throw new InvalidOperationException($"{key} must be configured when invitation delivery is enabled.");

    if (!Uri.TryCreate(Required("Worker:AcceptanceUri"), UriKind.Absolute, out var acceptanceUri))
        throw new InvalidOperationException("Worker:AcceptanceUri must be an absolute HTTPS URL.");

    InvitationDeliveryProcessor.ValidateAcceptanceUri(acceptanceUri);

    if (!Uri.TryCreate(Required("Worker:KeyVaultUri"), UriKind.Absolute, out var vaultUri))
        throw new InvalidOperationException("Worker:KeyVaultUri must be an HTTPS origin.");

    var maxAttempts = builder.Configuration.GetValue("Worker:InvitationMaxAttempts", 5);
    if (maxAttempts is < 1 or > 100)
        throw new InvalidOperationException("Worker:InvitationMaxAttempts must be between 1 and 100.");

    var keys = KeyVaultInvitationEncryptionKeyProvider.Create(vaultUri, Required("Worker:InvitationKeySecretName"), TimeProvider.System,
        builder.Configuration.GetValue<bool>("Worker:KeyVaultUseAzureCliCredential"), builder.Environment.IsDevelopment(),
        builder.Configuration["Worker:KeyVaultManagedIdentityClientId"]);
    var emailSettings = new SendGridSettings(Required("Worker:SendGridApiKey"), Required("Worker:SendGridSenderEmail"),
        Required("Worker:SendGridTemplateId"));
    builder.Services.AddSingleton<IInvitationEncryptionKeyProvider>(keys);
    builder.Services.AddSingleton<IInvitationSecretProtector, InvitationSecretProtector>();
    builder.Services.AddSingleton<IInvitationEmailProvider>(_ => new SendGridInvitationEmailProvider(emailSettings));
    builder.Services.AddScoped(provider => new InvitationDeliveryProcessor(provider.GetRequiredService<IInvitationDeliveryStore>(),
        provider.GetRequiredService<IInvitationSecretProtector>(), provider.GetRequiredService<IInvitationEmailProvider>(), acceptanceUri, maxAttempts));
    builder.Services.AddSingleton(new InvitationWorkerOptions(maxAttempts));
    builder.Services.AddHostedService<InvitationDeliveryWorker>();
}

using var host = builder.Build();
if (!deliveryEnabled)
    host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Identity.Worker").LogWarning("Invitation delivery is disabled.");

if (!deliveryEnabled && !maintenanceEnabled && !monitoringEnabled && !providerLogsEnabled)
    host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Identity.Worker").LogWarning("No worker processing is enabled.");

await host.RunAsync();
