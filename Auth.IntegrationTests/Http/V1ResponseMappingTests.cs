using System.Text.Json;
using Auth.Api.Features.Audit;
using Auth.Api.Features.Catalog;
using Auth.Api.Features.Memberships;
using Auth.Api.Features.Onboarding;
using Auth.Api.Features.Organizations;
using Auth.Api.Features.Users;
using Auth.Application.Features.Audit;
using Auth.Application.Features.Catalog;
using Auth.Application.Features.Memberships;
using Auth.Application.Features.Onboarding;
using Auth.Application.Features.Organizations;
using Auth.Application.Features.Organizations.Create;
using Auth.Application.Features.Users;
using Auth.Application.Features.Users.Current;
using Auth.Infrastructure.Persistence.Catalog;
using Xunit;

namespace Auth.IntegrationTests.Http;

/// <summary>Tests version-one response mapping and assembly dependency boundaries.</summary>
public sealed class V1ResponseMappingTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] ExpectedRolePermissions = ["read", "write"];

    /// <summary>Keeps application and infrastructure assemblies independent of HTTP contract types.</summary>
    [Fact]
    public void ApplicationAndInfrastructureDoNotReferenceHttpContracts()
    {
        Assert.DoesNotContain(typeof(ICatalogReader).Assembly.GetReferencedAssemblies(), reference => reference.Name == "Auth.Contracts");
        Assert.DoesNotContain(typeof(CatalogReader).Assembly.GetReferencedAssemblies(), reference => reference.Name == "Auth.Contracts");
    }

    /// <summary>Preserves every expected version-one response JSON property and value.</summary>
    [Fact]
    public void MappingsPreserveEveryVersionOneJsonPropertyAndValue()
    {
        var user = Guid.Parse("d8bc83ae-a55e-4824-8c43-86aecfef1983");
        var organization = Guid.Parse("8809ef38-c43e-4e51-95be-4b6686900a8d");
        var membership = Guid.Parse("7a6dd8ab-ebf6-4b43-844f-2a06bd643b06");
        var timestamp = new DateTimeOffset(2026, 2, 1, 12, 30, 0, TimeSpan.Zero);

        AssertJson(new { userId = user, organizationId = organization, membershipId = membership },
            new OnboardingResult(user, organization, membership).ToResponse());
        AssertJson(new { organizationId = organization, membershipId = membership, version = 9L },
            new CreatedOrganization(organization, membership, 9).ToResponse());
        AssertJson(new { id = organization, name = "Organization", version = 9L },
            new OrganizationDetails(organization, "Organization", 9).ToResponse());
        AssertJson(new { id = user, displayName = "User", email = "user@example.invalid" },
            new CurrentUserDetails(user, "User", "user@example.invalid").ToResponse());
        AssertJson(new { id = organization, name = "Organization", membershipId = membership, role = "Owner" },
            new CurrentUserOrganizationDetails(organization, "Organization", membership, "Owner").ToResponse());
        AssertJson(new { id = user, displayName = "Tenant User", email = "user@example.invalid", status = "active", version = 4L },
            new TenantUserDetails(user, "Tenant User", "user@example.invalid", "active", 4).ToResponse());
        AssertJson(new { id = membership, userId = user, role = "User", isActive = true, version = 4L },
            new MembershipDetails(membership, user, "User", true, 4).ToResponse());
        AssertJson(new { id = membership, actorType = "user", actorId = "actor", action = "changed", targetType = "user", targetId = "target", occurredAt = timestamp, reason = (string?)null, correlationId = "correlation" },
            new AuditRecordDetails(membership, "user", "actor", "changed", "user", "target", timestamp, null, "correlation").ToResponse());
        AssertJson(new { id = membership, code = "Owner", permissions = ExpectedRolePermissions },
            new RoleDetails(membership, "Owner", ["read", "write"]).ToResponse());
        AssertJson(new { id = membership, code = "read" }, new PermissionDetails(membership, "read").ToResponse());
    }

    /// <summary>Serializes and compares expected and actual values using the version-one JSON settings.</summary>
    /// <typeparam name="TExpected">The type of the expected JSON value.</typeparam>
    /// <typeparam name="TActual">The type of the actual response value.</typeparam>
    /// <param name="expected">The expected value to serialize.</param>
    /// <param name="actual">The actual value to serialize and compare.</param>
    private static void AssertJson<TExpected, TActual>(TExpected expected, TActual actual)
    {
        var expectedJson = JsonSerializer.SerializeToElement(expected, JsonOptions);
        var actualJson = JsonSerializer.SerializeToElement(actual, JsonOptions);
        Assert.True(JsonElement.DeepEquals(expectedJson, actualJson), $"Expected {expectedJson}, got {actualJson}.");
    }
}
