using Auth.Infrastructure.Persistence.Auditing;
using Auth.Infrastructure.Persistence.Authorization;
using Auth.Infrastructure.Persistence.Catalog;
using Auth.Infrastructure.Persistence.Concurrency;
using Auth.Infrastructure.Persistence.Configurations;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Idempotency;
using Auth.Infrastructure.Persistence.Identifiers;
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
using Auth.Infrastructure.Persistence.Pagination;
using Auth.Infrastructure.Persistence.ProviderLogs;
using Auth.Infrastructure.Persistence.Users;
using Auth.Infrastructure.Persistence.Users.Update;
using Xunit;

namespace Auth.IntegrationTests.Architecture;

/// <summary>Verifies persistence types are organized by responsibility.</summary>
public sealed class PersistenceOrganizationTests
{
    /// <summary>Checks persistence types use their expected responsibility namespaces.</summary>
    [Fact]
    public void PersistenceTypesAreGroupedByResponsibility()
    {
        AssertNamespace("Database", typeof(AuthDbContext), typeof(AuthDbContextFactory), typeof(DatabaseConnectivity));
        AssertNamespace("Configurations", typeof(AuditRecordConfiguration), typeof(ExternalIdentityConfiguration),
            typeof(IdempotencyRecordConfiguration), typeof(InvitationConfiguration), typeof(MembershipConfiguration),
            typeof(OrganizationConfiguration), typeof(OutboxSecretConfiguration), typeof(PermissionConfiguration),
            typeof(ProviderCheckpointConfiguration), typeof(ProviderEventReceiptConfiguration), typeof(RoleConfiguration),
            typeof(RolePermissionConfiguration), typeof(UserConfiguration), typeof(CatalogSeedId));
        AssertNamespace("Authorization", typeof(UserTenantAuthorization),
            typeof(LockedTenantActor), typeof(RolePermissions));
        AssertNamespace("Users", typeof(CurrentUserStore), typeof(TenantUserReader));
        AssertNamespace("Users.Update", typeof(TenantUserUpdateStore), typeof(TenantUserUpdateTransaction));
        AssertNamespace("Catalog", typeof(CatalogReader));
        AssertNamespace("Organizations", typeof(OrganizationReader));
        AssertNamespace("Organizations.Create", typeof(OrganizationCreationStore));
        AssertNamespace("Organizations.Update", typeof(OrganizationUpdateStore), typeof(OrganizationUpdateTransaction));
        AssertNamespace("Organizations.TransferOwnership", typeof(OwnershipTransferStore), typeof(OwnershipTransferTransaction));
        AssertNamespace("Memberships", typeof(MembershipMapping), typeof(MembershipMutationStore), typeof(MembershipMutationTransaction), typeof(MembershipReader));
        AssertNamespace("Invitations", typeof(InvitationReader));
        AssertNamespace("Invitations.Accept", typeof(InvitationAcceptanceStore), typeof(InvitationAcceptanceTransaction));
        AssertNamespace("Invitations.Create", typeof(InvitationCreationStore), typeof(InvitationCreationTransaction));
        AssertNamespace("Invitations.Revoke", typeof(InvitationRevocationStore), typeof(InvitationRevocationTransaction));
        AssertNamespace("Invitations.Delivery", typeof(InvitationDeliveryStore));
        AssertNamespace("Onboarding", typeof(OnboardingStore));
        AssertNamespace("ProviderLogs", typeof(ProviderLogStore));
        AssertNamespace("Operations", typeof(OperationalCleanupStore), typeof(OperationalMonitorStore),
            typeof(AuditHealthMonitorStore), typeof(ProviderCheckpointMonitorStore));
        AssertNamespace("Auditing", typeof(AuditRecords), typeof(AuditReader));
        AssertNamespace("Pagination", typeof(TenantReadPage));
        AssertNamespace("Idempotency", typeof(IdempotencyHash), typeof(IdempotencyRecords));
        AssertNamespace("Concurrency", typeof(CoreLock));
        AssertNamespace("Identifiers", typeof(OrdinalString));
    }

    private static void AssertNamespace(string folder, params Type[] types) =>
        Assert.All(types, type => Assert.Equal($"Auth.Infrastructure.Persistence.{folder}", type.Namespace));
}
