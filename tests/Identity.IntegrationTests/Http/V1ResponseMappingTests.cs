using System.Text.Json;
using Identity.Api.Features.Audit;
using Identity.Api.Features.Catalog;
using Identity.Api.Features.Memberships;
using Identity.Api.Features.Onboarding;
using Identity.Api.Features.Organizations;
using Identity.Api.Features.Users;
using Identity.Application.Features.Audit;
using Identity.Application.Features.Catalog;
using Identity.Application.Features.Memberships;
using Identity.Application.Features.Onboarding;
using Identity.Application.Features.Organizations;
using Identity.Application.Features.Organizations.Create;
using Identity.Application.Features.Users;
using Identity.Application.Features.Users.Current;
using Identity.Infrastructure.Persistence.Catalog;
using Xunit;

namespace Identity.IntegrationTests.Http;

/// <summary>Tests version-one response mapping and assembly dependency boundaries.</summary>
public sealed class V1ResponseMappingTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] ExpectedRolePermissions = ["read", "write"];

    /// <summary>Keeps application and infrastructure assemblies independent of HTTP contract types.</summary>
    [Fact]
    public void ApplicationAndInfrastructureDoNotReferenceHttpContracts()
    {
        Assert.DoesNotContain(typeof(ICatalogReader).Assembly.GetReferencedAssemblies(), reference => reference.Name == "Identity.Contracts");
        Assert.DoesNotContain(typeof(CatalogReader).Assembly.GetReferencedAssemblies(), reference => reference.Name == "Identity.Contracts");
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
        AssertJson(new { id = organization, name = "Organization", version = 9L, description = (string?)null },
            new OrganizationDetails(organization, "Organization", 9).ToResponse());
        AssertJson(new { id = user, email = "user@example.invalid", ownsOrganization = false },
            new CurrentUserDetails(user, "user@example.invalid", false).ToResponse());
        AssertJson(new { id = organization, name = "Organization", membershipId = membership, role = "Owner", description = (string?)null, membershipVersion = (long?)null },
            new CurrentUserOrganizationDetails(organization, "Organization", membership, "Owner").ToResponse());
        AssertJson(new { id = user, email = "user@example.invalid", status = "active", version = 4L },
            new TenantUserDetails(user, "user@example.invalid", "active", 4).ToResponse());
        AssertJson(new { id = membership, userId = user, role = "User", isActive = true, version = 4L },
            new MembershipDetails(membership, user, "User", true, 4).ToResponse());
        AssertJson(new { id = membership, actorType = "user", actorId = "actor", action = "changed", targetType = "user", targetId = "target", occurredAt = timestamp, reason = (string?)null, correlationId = "correlation", actorEmail = (string?)null, affectedEmail = (string?)null },
            new AuditRecordDetails(membership, "user", "actor", "changed", "user", "target", timestamp, null, "correlation").ToResponse());
        AssertJson(new { id = membership, code = "Owner", permissions = ExpectedRolePermissions },
            new RoleDetails(membership, "Owner", ["read", "write"]).ToResponse());
        AssertJson(new { id = membership, code = "read" }, new PermissionDetails(membership, "read").ToResponse());
    }

    /// <summary>Maps the current membership version for safe self-removal.</summary>
    [Fact]
    public void CurrentOrganizationMappingIncludesMembershipVersion()
    {
        var organization = Guid.NewGuid();
        var membership = Guid.NewGuid();
        AssertJson(new { id = organization, name = "Organization", membershipId = membership, role = "Member", description = (string?)null, membershipVersion = 7L },
            new CurrentUserOrganizationDetails(organization, "Organization", membership, "Member", MembershipVersion: 7).ToResponse());
    }

    /// <summary>Maps the optional current-person labels on audit responses.</summary>
    [Fact]
    public void AuditMappingIncludesCurrentPeople()
    {
        var id = Guid.NewGuid();
        var timestamp = DateTimeOffset.UtcNow;
        var record = new AuditRecordDetails(id, "user", "actor", "membership.created", "membership", "target",
            timestamp, null, "correlation", "actor@example.invalid", "affected@example.invalid");
        AssertJson(new
        {
            id,
            actorType = "user",
            actorId = "actor",
            action = "membership.created",
            targetType = "membership",
            targetId = "target",
            occurredAt = timestamp,
            reason = (string?)null,
            correlationId = "correlation",
            actorEmail = "actor@example.invalid",
            affectedEmail = "affected@example.invalid"
        }, record.ToResponse());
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
