using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Authorization;
using Identity.Infrastructure.Persistence.Catalog;
using Identity.Infrastructure.Persistence.Concurrency;
using Identity.Infrastructure.Persistence.Configurations;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Idempotency;
using Identity.Infrastructure.Persistence.Identifiers;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Invitations.Accept;
using Identity.Infrastructure.Persistence.Invitations.Create;
using Identity.Infrastructure.Persistence.Invitations.Delivery;
using Identity.Infrastructure.Persistence.Invitations.Revoke;
using Identity.Infrastructure.Persistence.Memberships;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Persistence.Operations;
using Identity.Infrastructure.Persistence.Organizations;
using Identity.Infrastructure.Persistence.Organizations.Create;
using Identity.Infrastructure.Persistence.Organizations.TransferOwnership;
using Identity.Infrastructure.Persistence.Organizations.Update;
using Identity.Infrastructure.Persistence.Pagination;
using Identity.Infrastructure.Persistence.ProviderLogs;
using Identity.Infrastructure.Persistence.Users;
using Identity.Infrastructure.Persistence.Users.Update;
using Xunit;

namespace Identity.IntegrationTests.Architecture;

/// <summary>Verifies persistence types are organized by responsibility.</summary>
public sealed class PersistenceOrganizationTests
{
    /// <summary>Checks persistence types use their expected responsibility namespaces.</summary>
    [Fact]
    public void PersistenceTypesAreGroupedByResponsibility()
    {
        AssertNamespace("Database", typeof(IdentityDbContext), typeof(IdentityDbContextFactory), typeof(DatabaseConnectivity));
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
        Assert.All(types, type => Assert.Equal($"Identity.Infrastructure.Persistence.{folder}", type.Namespace));
}
