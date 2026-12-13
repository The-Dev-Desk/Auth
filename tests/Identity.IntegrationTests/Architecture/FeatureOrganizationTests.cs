using Identity.Api.Features.Audit;
using Identity.Api.Features.Catalog;
using Identity.Api.Features.Invitations;
using Identity.Api.Features.Memberships;
using Identity.Api.Features.Onboarding;
using Identity.Api.Features.Organizations;
using Identity.Api.Features.Users;
using Identity.Application.Features.Audit;
using Identity.Application.Features.Catalog;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Delivery;
using Identity.Application.Features.Invitations.Revoke;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Application.Features.Memberships;
using Identity.Application.Features.Memberships.ChangeRole;
using Identity.Application.Features.Memberships.Remove;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Application.Features.Organizations.Update;
using Identity.Application.Features.Users;
using Identity.Application.Features.Users.Current;
using Identity.Application.Features.Users.Update;
using Identity.Application.Identity;
using Identity.Application.Operations;
using Identity.Contracts.V1.Audit;
using Identity.Contracts.V1.Catalog;
using Identity.Contracts.V1.Invitations;
using Identity.Contracts.V1.Memberships;
using Identity.Contracts.V1.Users;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Security;
using Xunit;

namespace Identity.IntegrationTests.Architecture;

/// <summary>Verifies feature-oriented namespaces across application layers.</summary>
public sealed class FeatureOrganizationTests
{
    /// <summary>Checks endpoint and feature types reside in their expected namespaces.</summary>
    [Fact]
    public void EndpointAndFeatureTypesUseFeatureNamespaces()
    {
        AssertApiFeature("Audit", typeof(AuditEndpoints), typeof(AuditResponseMapping));
        AssertApiFeature("Catalog", typeof(CatalogEndpoints), typeof(CatalogResponseMapping));
        AssertApiFeature("Invitations", typeof(InvitationEndpoints), typeof(ListInvitationsEndpoint), typeof(InvitationResponseMapping));
        AssertNamespace("Identity.Api.Features.Invitations.Create", typeof(Identity.Api.Features.Invitations.Create.CreateInvitationEndpoint));
        AssertNamespace("Identity.Api.Features.Invitations.Accept", typeof(Identity.Api.Features.Invitations.Accept.AcceptInvitationEndpoint));
        AssertNamespace("Identity.Api.Features.Invitations.Revoke", typeof(Identity.Api.Features.Invitations.Revoke.RevokeInvitationEndpoint));
        AssertApiFeature("Memberships", typeof(MembershipEndpoints), typeof(MembershipResponseMapping));
        AssertApiFeature("Onboarding", typeof(OnboardingEndpoints), typeof(OnboardingResponseMapping));
        AssertApiFeature("Organizations", typeof(OrganizationEndpoints), typeof(OrganizationMutationEndpoints), typeof(OrganizationResponseMapping));
        AssertApiFeature("Users", typeof(CurrentUserEndpoints), typeof(TenantUserEndpoints), typeof(UserResponseMapping));

        Assert.Equal("Identity.Application.Features.Audit", typeof(IAuditReader).Namespace);
        Assert.Equal("Identity.Application.Features.Catalog", typeof(ICatalogReader).Namespace);
        Assert.Equal("Identity.Application.Features.Invitations", typeof(IInvitationReader).Namespace);
        Assert.Equal("Identity.Application.Features.Invitations.Create", typeof(CreateInvitationService).Namespace);
        Assert.Equal("Identity.Application.Features.Invitations.Accept", typeof(AcceptInvitationService).Namespace);
        Assert.Equal("Identity.Application.Features.Invitations.Revoke", typeof(RevokeInvitationService).Namespace);
        AssertNamespace("Identity.Application.Features.Invitations.Create", typeof(CreateInvitationInput), typeof(IInvitationCreationStore), typeof(IInvitationCreationTransaction), typeof(PreparedInvitation), typeof(InvitationCreationResult), typeof(InvitationCreationStatus));
        AssertNamespace("Identity.Application.Features.Invitations.Accept", typeof(IInvitationAcceptanceStore), typeof(IInvitationAcceptanceTransaction), typeof(InvitationAcceptanceState), typeof(InvitationAcceptanceIdentity), typeof(InvitationAcceptanceResult), typeof(InvitationAcceptanceStatus));
        AssertNamespace("Identity.Application.Features.Invitations.Revoke", typeof(IInvitationRevocationStore), typeof(IInvitationRevocationTransaction), typeof(InvitationRevocationState), typeof(InvitationRevocationResult), typeof(InvitationRevocationStatus));
        AssertNamespace("Identity.Application.Features.Invitations", typeof(InvitationMetadata), typeof(InvitationToken));
        Assert.Equal("Identity.Application.Features.Memberships", typeof(IMembershipReader).Namespace);
        Assert.Equal("Identity.Application.Features.Memberships.ChangeRole", typeof(ChangeMembershipRoleService).Namespace);
        Assert.Equal("Identity.Application.Features.Memberships.ChangeRole", typeof(ChangeMembershipRoleInput).Namespace);
        Assert.Equal("Identity.Application.Features.Memberships.Remove", typeof(RemoveMembershipService).Namespace);
        Assert.Equal("Identity.Application.Features.Memberships.Remove", typeof(RemoveMembershipInput).Namespace);
        Assert.Equal("Identity.Application.Features.Onboarding", typeof(OnboardingService).Namespace);
        Assert.Equal("Identity.Application.Features.Organizations", typeof(IOrganizationReader).Namespace);
        Assert.Equal("Identity.Application.Features.Organizations.Create", typeof(CreateOrganizationService).Namespace);
        Assert.Equal("Identity.Application.Features.Organizations.TransferOwnership", typeof(OwnershipTransferService).Namespace);
        Assert.Equal("Identity.Application.Features.Organizations.TransferOwnership", typeof(TransferOwnershipInput).Namespace);
        Assert.Equal("Identity.Application.Features.Organizations.TransferOwnership", typeof(OwnershipTransferReasonRules).Namespace);
        Assert.Equal("Identity.Application.Features.Organizations.Update", typeof(UpdateOrganizationService).Namespace);
        Assert.Equal("Identity.Application.Features.Organizations.Update", typeof(IOrganizationUpdateTransaction).Namespace);
        Assert.Equal("Identity.Application.Features.Users", typeof(ITenantUserReader).Namespace);
        Assert.Equal("Identity.Application.Features.Users.Current", typeof(ICurrentUserStore).Namespace);
        Assert.Equal("Identity.Application.Features.Users.Current", typeof(CurrentUserDetails).Namespace);
        Assert.Equal("Identity.Application.Features.Users.Current", typeof(CurrentUserOrganizationDetails).Namespace);
        Assert.Equal("Identity.Application.Features.Users.Update", typeof(UpdateTenantUserService).Namespace);
        Assert.Equal("Identity.Application.Features.Users.Update", typeof(ITenantUserUpdateStore).Namespace);
        Assert.Equal("Identity.Application.Features.Users.Update", typeof(TenantUserDisplayNameRules).Namespace);
        AssertNamespace("Identity.Application.Features.Users.Update", typeof(ITenantUserUpdateTransaction), typeof(TenantUserUpdateState), typeof(TenantUserUpdateResult), typeof(TenantUserUpdateStatus));
        Assert.Equal("Identity.Application.Features.Users", typeof(TenantUserDetails).Namespace);

        Assert.Equal("Identity.Application.Identity", typeof(IIdentityProvider).Namespace);
        Assert.Equal("Identity.Application.Identity", typeof(IdentityProfile).Namespace);
        Assert.Equal("Identity.Application.Identity", typeof(IdentityNotVerifiedException).Namespace);
        Assert.Equal("Identity.Application.Identity", typeof(IdentityProviderUnavailableException).Namespace);
        Assert.Equal("Identity.Application.Operations", typeof(IOperationalMonitor).Namespace);
        Assert.Equal("Identity.Application.Operations", typeof(AuditHealth).Namespace);
        Assert.Equal("Identity.Application.Features.Invitations.Delivery", typeof(DeliveryRetryBackoff).Namespace);
        Assert.Equal("Identity.Infrastructure.Persistence.Database", typeof(IDatabaseConnectivity).Namespace);
        Assert.Equal("Identity.Infrastructure.Security", typeof(IInvitationEncryptionKeyProvider).Namespace);
        Assert.Equal("Identity.Infrastructure.Security", typeof(InvitationEncryptionKey).Namespace);
        Assert.Equal("Identity.Application.Features.Invitations.Secrets", typeof(IInvitationSecretProtector).Namespace);
        Assert.Same(typeof(IInvitationEncryptionKeyProvider).Assembly, typeof(IDatabaseConnectivity).Assembly);
        Assert.NotSame(typeof(IInvitationSecretProtector).Assembly, typeof(IInvitationEncryptionKeyProvider).Assembly);

        Assert.Equal("Identity.Contracts.V1.Audit", typeof(AuditRecordResponse).Namespace);
        Assert.Equal("Identity.Contracts.V1.Catalog", typeof(RoleResponse).Namespace);
        Assert.Equal("Identity.Contracts.V1.Invitations", typeof(InvitationResponse).Namespace);
        Assert.Equal("Identity.Contracts.V1.Memberships", typeof(MembershipResponse).Namespace);
        Assert.Equal("Identity.Contracts.V1.Memberships", typeof(ChangeMembershipRoleResponse).Namespace);
        Assert.Equal("Identity.Contracts.V1.Organizations", typeof(Identity.Contracts.V1.Organizations.UpdateOrganizationResponse).Namespace);
        Assert.Equal("Identity.Contracts.V1.Users", typeof(TenantUserResponse).Namespace);
    }

    private static void AssertApiFeature(string feature, params Type[] types) =>
        Assert.All(types, type => Assert.Equal($"Identity.Api.Features.{feature}", type.Namespace));

    private static void AssertNamespace(string expected, params Type[] types) =>
        Assert.All(types, type => Assert.Equal(expected, type.Namespace));
}
