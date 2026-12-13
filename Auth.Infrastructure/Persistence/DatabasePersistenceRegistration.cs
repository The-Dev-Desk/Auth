using Auth.Application;
using Auth.Application.Authorization;
using Auth.Application.Features.Audit;
using Auth.Application.Features.Catalog;
using Auth.Application.Features.Invitations;
using Auth.Application.Features.Invitations.Accept;
using Auth.Application.Features.Invitations.Create;
using Auth.Application.Features.Invitations.Delivery;
using Auth.Application.Features.Invitations.Revoke;
using Auth.Application.Features.Memberships;
using Auth.Application.Features.Onboarding;
using Auth.Application.Features.Organizations;
using Auth.Application.Features.Organizations.Create;
using Auth.Application.Features.Organizations.TransferOwnership;
using Auth.Application.Features.Organizations.Update;
using Auth.Application.Features.Users;
using Auth.Application.Features.Users.Current;
using Auth.Application.Features.Users.Update;
using Auth.Application.Operations;
using Auth.Application.ProviderLogs;
using Auth.Infrastructure.Persistence.Auditing;
using Auth.Infrastructure.Persistence.Authorization;
using Auth.Infrastructure.Persistence.Catalog;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Invitations;
using Auth.Infrastructure.Persistence.Invitations.Accept;
using Auth.Infrastructure.Persistence.Invitations.Create;
using Auth.Infrastructure.Persistence.Invitations.Delivery;
using Auth.Infrastructure.Persistence.Invitations.Revoke;
using Auth.Infrastructure.Persistence.Memberships;
using Auth.Infrastructure.Persistence.Onboarding;
using Auth.Infrastructure.Persistence.Operations;
using Auth.Infrastructure.Persistence.Organizations;
using Auth.Infrastructure.Persistence.Organizations.Create;
using Auth.Infrastructure.Persistence.Organizations.TransferOwnership;
using Auth.Infrastructure.Persistence.Organizations.Update;
using Auth.Infrastructure.Persistence.ProviderLogs;
using Auth.Infrastructure.Persistence.Users;
using Auth.Infrastructure.Persistence.Users.Update;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.Infrastructure.Persistence;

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
        services.AddScoped<IOnboardingStore, OnboardingStore>();
        services.AddScoped<ICurrentUserStore, CurrentUserStore>();
        services.AddScoped<IUserTenantAuthorization, UserTenantAuthorization>();
        services.AddScoped<ICatalogReader, CatalogReader>();
        services.AddScoped<ITenantUserReader, TenantUserReader>();
        services.AddScoped<IMembershipReader, MembershipReader>();
        services.AddScoped<IAuditReader, AuditReader>();
        services.AddScoped<ITenantUserUpdateStore, TenantUserUpdateStore>();
        services.AddScoped<IOwnershipTransferStore, OwnershipTransferStore>();
        services.AddScoped<IOrganizationReader, OrganizationReader>();
        services.AddScoped<IOrganizationCreationStore, OrganizationCreationStore>();
        services.AddScoped<IOrganizationUpdateStore, OrganizationUpdateStore>();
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
        services.AddScoped<IInvitationRevocationStore, InvitationRevocationStore>();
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
        services.AddKeyedScoped<AuthDbContext>("provider-log", (_, _) =>
            new AuthDbContext(Options(connectionString)));
        services.AddScoped<IProviderLogStore>(p => new ProviderLogStore(
            p.GetRequiredKeyedService<AuthDbContext>("provider-log"), p.GetRequiredService<TimeProvider>(),
            p.GetRequiredService<IProviderLogUrlValidator>()));
        return services;
    }

    private static void AddContext(IServiceCollection services, string connectionString) =>
        services.AddDbContext<AuthDbContext>(options => ConfigureContext(options, connectionString));

    private static DbContextOptions<AuthDbContext> Options(string connectionString)
    {
        var options = new DbContextOptionsBuilder<AuthDbContext>();
        ConfigureContext(options, connectionString);
        return options.Options;
    }

    private static void ConfigureContext(DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(AuthDbContext.MigrationsHistoryTable));
}
