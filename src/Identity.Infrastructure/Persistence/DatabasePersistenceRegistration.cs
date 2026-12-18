using Identity.Application;
using Identity.Application.Authorization;
using Identity.Application.Features.Audit;
using Identity.Application.Features.Catalog;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Delivery;
using Identity.Application.Features.Invitations.Prepare;
using Identity.Application.Features.Invitations.Resend;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Application.Features.Memberships;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Features.Organizations.Recovery;
using Identity.Application.Features.Organizations.Sso;
using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Application.Features.Organizations.Update;
using Identity.Application.Features.Users;
using Identity.Application.Features.Users.Current;
using Identity.Application.Identity;
using Identity.Application.Operations;
using Identity.Application.ProviderLogs;
using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Catalog;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Idempotency;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Invitations.Accept;
using Identity.Infrastructure.Persistence.Invitations.Create;
using Identity.Infrastructure.Persistence.Invitations.Delivery;
using Identity.Infrastructure.Persistence.Invitations.Prepare;
using Identity.Infrastructure.Persistence.Invitations.Resend;
using Identity.Infrastructure.Persistence.Invitations.Revoke;
using Identity.Infrastructure.Persistence.Memberships;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Operations;
using Identity.Infrastructure.Persistence.Organizations;
using Identity.Infrastructure.Persistence.Organizations.Create;
using Identity.Infrastructure.Persistence.Organizations.Recovery;
using Identity.Infrastructure.Persistence.Organizations.Sso;
using Identity.Infrastructure.Persistence.Organizations.TransferOwnership;
using Identity.Infrastructure.Persistence.Organizations.Update;
using Identity.Infrastructure.Persistence.ProviderLogs;
using Identity.Infrastructure.Persistence.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Identity.Infrastructure.Persistence;

/// <summary>Registers application database persistence.</summary>
public static class DatabasePersistenceRegistration
{
    /// <summary>Registers API persistence and connectivity checks.</summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="connectionString">The API database connection string.</param>
    /// <returns>The configured service collection.</returns>
    public static IServiceCollection AddApiDatabase(this IServiceCollection services, string connectionString)
    {
        AddContext(services, connectionString);
        services.AddScoped<IDatabaseConnectivity, DatabaseConnectivity>();
        services.AddScoped<IVerificationResendLimiter, VerificationResendLimiter>();
        services.AddScoped<ISharedRateLimiter, SharedRateLimiter>();
        services.AddScoped<IIdentityAccessStore, IdentityAccessStore>();
        services.AddScoped<IOnboardingStore, OnboardingStore>();
        services.AddScoped<ICurrentUserStore, CurrentUserStore>();
        services.AddScoped<IAccountRegistrationStore, AccountRegistrationStore>();
        services.AddScoped<IUserTenantAuthorization, UserTenantAuthorization>();
        services.AddScoped<ICatalogReader, CatalogReader>();
        services.AddScoped<ITenantUserReader, TenantUserReader>();
        services.AddScoped<IMembershipReader, MembershipReader>();
        services.AddScoped<IAuditReader, AuditReader>();
        services.AddScoped<IOwnershipTransferStore, OwnershipTransferStore>();
        services.AddScoped<IOrganizationReader, OrganizationReader>();
        services.AddScoped<IOrganizationCreationStore, OrganizationCreationStore>();
        services.AddScoped<IOrganizationCreationAttemptStore, OrganizationCreationAttemptStore>();
        services.AddScoped<IOrganizationUpdateStore, OrganizationUpdateStore>();
        services.AddScoped<IOrganizationRecoveryStore, OrganizationRecoveryStore>();
        services.AddScoped<IMembershipMutationStore, MembershipMutationStore>();
        return services;
    }

    /// <summary>Registers invitation persistence when invitation workflows are enabled.</summary>
    /// <param name="services">The service collection containing database persistence registrations.</param>
    /// <returns>The configured service collection.</returns>
    public static IServiceCollection AddInvitationDatabase(this IServiceCollection services)
    {
        services.AddScoped<IInvitationCreationStore, InvitationCreationStore>();
        services.AddScoped<IInvitationAcceptanceStore, InvitationAcceptanceStore>();
        services.AddScoped<IInvitationConnectionLookup, InvitationConnectionLookup>();
        services.AddScoped<ISsoSetupStore, SsoSetupStore>();
        services.AddScoped<IEnterpriseIdentityAccess, EnterpriseIdentityAccess>();
        services.AddScoped<IInvitationPreparationStore, InvitationPreparationStore>();
        services.AddScoped<IInvitationRevocationStore, InvitationRevocationStore>();
        services.AddScoped<IInvitationResendStore, InvitationResendStore>();
        services.AddScoped<IInvitationReader, InvitationReader>();
        return services;
    }

    /// <summary>Registers worker persistence.</summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="connectionString">The worker database connection string.</param>
    /// <returns>The configured service collection.</returns>
    public static IServiceCollection AddWorkerDatabase(this IServiceCollection services, string connectionString)
    {
        AddContext(services, connectionString);
        services.AddScoped<IInvitationDeliveryStore, InvitationDeliveryStore>();
        services.AddScoped<IOperationalCleanupStore, OperationalCleanupStore>();
        services.AddScoped<IOperationalMonitor, OperationalMonitorStore>();
        services.AddScoped<IAuditHealthMonitor, AuditHealthMonitorStore>();
        services.AddScoped<IProviderCheckpointMonitor, ProviderCheckpointMonitorStore>();
        return services;
    }

    /// <summary>Registers provider-log persistence with its separate database connection.</summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="connectionString">The separately authorized provider-log database connection string.</param>
    /// <returns>The configured service collection.</returns>
    public static IServiceCollection AddProviderLogDatabase(this IServiceCollection services, string connectionString)
    {
        services.AddKeyedScoped<IdentityDbContext>("provider-log", (_, _) =>
            new IdentityDbContext(Options(connectionString)));
        services.AddScoped<IProviderLogStore>(p => new ProviderLogStore(
            p.GetRequiredKeyedService<IdentityDbContext>("provider-log"), p.GetRequiredService<TimeProvider>(),
            p.GetRequiredService<IProviderLogUrlValidator>()));
        return services;
    }

    private static void AddContext(IServiceCollection services, string connectionString) =>
        services.AddDbContext<IdentityDbContext>(options => ConfigureContext(options, connectionString));

    private static DbContextOptions<IdentityDbContext> Options(string connectionString)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        ConfigureContext(options, connectionString);
        return options.Options;
    }

    private static void ConfigureContext(DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(IdentityDbContext.MigrationsHistoryTable));
}
