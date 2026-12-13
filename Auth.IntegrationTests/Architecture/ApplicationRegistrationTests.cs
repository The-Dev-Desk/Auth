using Auth.Api;
using Auth.Application.Authorization;
using Auth.Application.Features.Audit;
using Auth.Application.Features.Catalog;
using Auth.Application.Features.Invitations;
using Auth.Application.Features.Invitations.Accept;
using Auth.Application.Features.Invitations.Create;
using Auth.Application.Features.Invitations.Revoke;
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
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Auth.IntegrationTests.Architecture;

/// <summary>Verifies IAM service and endpoint registration.</summary>
public sealed class ApplicationRegistrationTests
{
    /// <summary>Checks service registration, authenticated routes, and invitation feature gating.</summary>
    /// <param name="invitationsEnabled">Whether invitation services and endpoints are enabled.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IamRegistersServicesAndGatesInvitations(bool invitationsEnabled)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Iam:Enabled", "true");
            builder.UseSetting("Iam:Issuer", "https://identity.example.invalid/");
            builder.UseSetting("Iam:Audience", "https://api.example.invalid/");
            builder.UseSetting("Iam:Auth0ClientId", "test-client");
            builder.UseSetting("Iam:Auth0ClientSecret", "test-placeholder");
            builder.UseSetting("Iam:TenantMfaClaimNamespace", "https://claims.example.invalid/auth/");
            builder.UseSetting("Iam:TenantMfaAllowedClients:0", "test-client");
            builder.UseSetting("ConnectionStrings:Auth", "Server=127.0.0.1,1;Database=auth;User ID=test;Connect Timeout=1;Encrypt=True;TrustServerCertificate=True");
            builder.UseSetting("Iam:InvitationsEnabled", invitationsEnabled.ToString());
            if (invitationsEnabled)
            {
                builder.UseSetting("Iam:KeyVaultUri", "https://example.vault.azure.net/");
                builder.UseSetting("Iam:KeyVaultInvitationKeySecretName", "invitation-key");
            }
        });
        using var scope = factory.Services.CreateScope();
        Type[] alwaysEnabled =
        [
            typeof(OnboardingService), typeof(CreateOrganizationService), typeof(UpdateOrganizationService),
            typeof(OwnershipTransferService), typeof(ChangeMembershipRoleService), typeof(RemoveMembershipService),
            typeof(UpdateTenantUserService), typeof(ICurrentUserStore), typeof(IOrganizationReader),
            typeof(ICatalogReader), typeof(ITenantUserReader), typeof(IMembershipReader), typeof(IAuditReader)
        ];
        Type[] invitationServices =
        [typeof(CreateInvitationService), typeof(AcceptInvitationService), typeof(RevokeInvitationService), typeof(IInvitationReader)];
        foreach (var type in alwaysEnabled)
            Assert.Single(scope.ServiceProvider.GetServices(type));
        foreach (var type in invitationServices)
        {
            var services = scope.ServiceProvider.GetServices(type);
            if (invitationsEnabled) Assert.Single(services);
            else Assert.Empty(services);
        }

        using var client = factory.CreateClient();
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/v1/", StringComparison.Ordinal) == true)
            .ToArray();
        Assert.NotEmpty(routes);
        Assert.All(routes, endpoint =>
        {
            Assert.DoesNotContain(endpoint.Metadata, item => item is IAllowAnonymous);
            Assert.Contains(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
                authorization => authorization.AuthenticationSchemes == JwtBearerDefaults.AuthenticationScheme);
        });
        var invitations = routes.Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/v1/invitations", StringComparison.Ordinal)).ToArray();
        Assert.Equal(invitationsEnabled ? 4 : 0, invitations.Length);
    }

    /// <summary>Checks that disabling IAM prevents feature endpoint mapping.</summary>
    [Fact]
    public void IamDisabledDoesNotMapFeatureEndpoints()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Iam:Enabled", "false");
        });
        using var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        Assert.DoesNotContain(endpoints, endpoint => endpoint.RoutePattern.RawText?.StartsWith("/v1/", StringComparison.Ordinal) == true);
    }
}
