using Auth.Api.Features.Audit;
using Auth.Api.Features.Catalog;
using Auth.Api.Features.Invitations;
using Auth.Api.Features.Memberships;
using Auth.Api.Features.Onboarding;
using Auth.Api.Features.Organizations;
using Auth.Api.Features.Users;
using Auth.Application.Features.Audit;
using Auth.Application.Features.Catalog;
using Auth.Application.Features.Invitations;
using Auth.Application.Features.Invitations.Accept;
using Auth.Application.Features.Invitations.Create;
using Auth.Application.Features.Invitations.Delivery;
using Auth.Application.Features.Invitations.Revoke;
using Auth.Application.Features.Invitations.Secrets;
using Auth.Application.Features.Memberships;
using Auth.Application.Features.Memberships.ChangeRole;
using Auth.Application.Features.Memberships.Remove;
using Auth.Application.Features.Onboarding;
using Auth.Application.Features.Organizations;
using Auth.Application.Features.Organizations.Create;
using Auth.Application.Features.Organizations.TransferOwnership;
using Auth.Application.Features.Organizations.Update;
using Auth.Application.Features.Users;
using Auth.Application.Features.Users.Current;
using Auth.Application.Features.Users.Update;
using Auth.Application.Identity;
using Auth.Application.Operations;
using Auth.Contracts.V1.Audit;
using Auth.Contracts.V1.Catalog;
using Auth.Contracts.V1.Invitations;
using Auth.Contracts.V1.Memberships;
using Auth.Contracts.V1.Users;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Security;
using Xunit;

namespace Auth.IntegrationTests.Architecture;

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
        AssertNamespace("Auth.Api.Features.Invitations.Create", typeof(Auth.Api.Features.Invitations.Create.CreateInvitationEndpoint));
        AssertNamespace("Auth.Api.Features.Invitations.Accept", typeof(Auth.Api.Features.Invitations.Accept.AcceptInvitationEndpoint));
        AssertNamespace("Auth.Api.Features.Invitations.Revoke", typeof(Auth.Api.Features.Invitations.Revoke.RevokeInvitationEndpoint));
        AssertApiFeature("Memberships", typeof(MembershipEndpoints), typeof(MembershipResponseMapping));
        AssertApiFeature("Onboarding", typeof(OnboardingEndpoints), typeof(OnboardingResponseMapping));
        AssertApiFeature("Organizations", typeof(OrganizationEndpoints), typeof(OrganizationMutationEndpoints), typeof(OrganizationResponseMapping));
        AssertApiFeature("Users", typeof(CurrentUserEndpoints), typeof(TenantUserEndpoints), typeof(UserResponseMapping));

        Assert.Equal("Auth.Application.Features.Audit", typeof(IAuditReader).Namespace);
        Assert.Equal("Auth.Application.Features.Catalog", typeof(ICatalogReader).Namespace);
        Assert.Equal("Auth.Application.Features.Invitations", typeof(IInvitationReader).Namespace);
        Assert.Equal("Auth.Application.Features.Invitations.Create", typeof(CreateInvitationService).Namespace);
        Assert.Equal("Auth.Application.Features.Invitations.Accept", typeof(AcceptInvitationService).Namespace);
        Assert.Equal("Auth.Application.Features.Invitations.Revoke", typeof(RevokeInvitationService).Namespace);
        AssertNamespace("Auth.Application.Features.Invitations.Create", typeof(CreateInvitationInput), typeof(IInvitationCreationStore), typeof(IInvitationCreationTransaction), typeof(PreparedInvitation), typeof(InvitationCreationResult), typeof(InvitationCreationStatus));
        AssertNamespace("Auth.Application.Features.Invitations.Accept", typeof(IInvitationAcceptanceStore), typeof(IInvitationAcceptanceTransaction), typeof(InvitationAcceptanceState), typeof(InvitationAcceptanceIdentity), typeof(InvitationAcceptanceResult), typeof(InvitationAcceptanceStatus));
        AssertNamespace("Auth.Application.Features.Invitations.Revoke", typeof(IInvitationRevocationStore), typeof(IInvitationRevocationTransaction), typeof(InvitationRevocationState), typeof(InvitationRevocationResult), typeof(InvitationRevocationStatus));
        AssertNamespace("Auth.Application.Features.Invitations", typeof(InvitationMetadata), typeof(InvitationToken));
        Assert.Equal("Auth.Application.Features.Memberships", typeof(IMembershipReader).Namespace);
        Assert.Equal("Auth.Application.Features.Memberships.ChangeRole", typeof(ChangeMembershipRoleService).Namespace);
        Assert.Equal("Auth.Application.Features.Memberships.ChangeRole", typeof(ChangeMembershipRoleInput).Namespace);
        Assert.Equal("Auth.Application.Features.Memberships.Remove", typeof(RemoveMembershipService).Namespace);
        Assert.Equal("Auth.Application.Features.Memberships.Remove", typeof(RemoveMembershipInput).Namespace);
        Assert.Equal("Auth.Application.Features.Onboarding", typeof(OnboardingService).Namespace);
        Assert.Equal("Auth.Application.Features.Organizations", typeof(IOrganizationReader).Namespace);
        Assert.Equal("Auth.Application.Features.Organizations.Create", typeof(CreateOrganizationService).Namespace);
        Assert.Equal("Auth.Application.Features.Organizations.TransferOwnership", typeof(OwnershipTransferService).Namespace);
        Assert.Equal("Auth.Application.Features.Organizations.TransferOwnership", typeof(TransferOwnershipInput).Namespace);
        Assert.Equal("Auth.Application.Features.Organizations.TransferOwnership", typeof(OwnershipTransferReasonRules).Namespace);
        Assert.Equal("Auth.Application.Features.Organizations.Update", typeof(UpdateOrganizationService).Namespace);
        Assert.Equal("Auth.Application.Features.Organizations.Update", typeof(IOrganizationUpdateTransaction).Namespace);
        Assert.Equal("Auth.Application.Features.Users", typeof(ITenantUserReader).Namespace);
        Assert.Equal("Auth.Application.Features.Users.Current", typeof(ICurrentUserStore).Namespace);
        Assert.Equal("Auth.Application.Features.Users.Current", typeof(CurrentUserDetails).Namespace);
        Assert.Equal("Auth.Application.Features.Users.Current", typeof(CurrentUserOrganizationDetails).Namespace);
        Assert.Equal("Auth.Application.Features.Users.Update", typeof(UpdateTenantUserService).Namespace);
        Assert.Equal("Auth.Application.Features.Users.Update", typeof(ITenantUserUpdateStore).Namespace);
        Assert.Equal("Auth.Application.Features.Users.Update", typeof(TenantUserDisplayNameRules).Namespace);
        AssertNamespace("Auth.Application.Features.Users.Update", typeof(ITenantUserUpdateTransaction), typeof(TenantUserUpdateState), typeof(TenantUserUpdateResult), typeof(TenantUserUpdateStatus));
        Assert.Equal("Auth.Application.Features.Users", typeof(TenantUserDetails).Namespace);

        Assert.Equal("Auth.Application.Identity", typeof(IIdentityProvider).Namespace);
        Assert.Equal("Auth.Application.Identity", typeof(IdentityProfile).Namespace);
        Assert.Equal("Auth.Application.Identity", typeof(IdentityNotVerifiedException).Namespace);
        Assert.Equal("Auth.Application.Identity", typeof(IdentityProviderUnavailableException).Namespace);
        Assert.Equal("Auth.Application.Operations", typeof(IOperationalMonitor).Namespace);
        Assert.Equal("Auth.Application.Operations", typeof(AuditHealth).Namespace);
        Assert.Equal("Auth.Application.Features.Invitations.Delivery", typeof(DeliveryRetryBackoff).Namespace);
        Assert.Equal("Auth.Infrastructure.Persistence.Database", typeof(IDatabaseConnectivity).Namespace);
        Assert.Equal("Auth.Infrastructure.Security", typeof(IInvitationEncryptionKeyProvider).Namespace);
        Assert.Equal("Auth.Infrastructure.Security", typeof(InvitationEncryptionKey).Namespace);
        Assert.Equal("Auth.Application.Features.Invitations.Secrets", typeof(IInvitationSecretProtector).Namespace);
        Assert.Same(typeof(IInvitationEncryptionKeyProvider).Assembly, typeof(IDatabaseConnectivity).Assembly);
        Assert.NotSame(typeof(IInvitationSecretProtector).Assembly, typeof(IInvitationEncryptionKeyProvider).Assembly);

        Assert.Equal("Auth.Contracts.V1.Audit", typeof(AuditRecordResponse).Namespace);
        Assert.Equal("Auth.Contracts.V1.Catalog", typeof(RoleResponse).Namespace);
        Assert.Equal("Auth.Contracts.V1.Invitations", typeof(InvitationResponse).Namespace);
        Assert.Equal("Auth.Contracts.V1.Memberships", typeof(MembershipResponse).Namespace);
        Assert.Equal("Auth.Contracts.V1.Memberships", typeof(ChangeMembershipRoleResponse).Namespace);
        Assert.Equal("Auth.Contracts.V1.Organizations", typeof(Auth.Contracts.V1.Organizations.UpdateOrganizationResponse).Namespace);
        Assert.Equal("Auth.Contracts.V1.Users", typeof(TenantUserResponse).Namespace);
    }

    private static void AssertApiFeature(string feature, params Type[] types) =>
        Assert.All(types, type => Assert.Equal($"Auth.Api.Features.{feature}", type.Namespace));

    private static void AssertNamespace(string expected, params Type[] types) =>
        Assert.All(types, type => Assert.Equal(expected, type.Namespace));
}
