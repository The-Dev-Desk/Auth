using System.Text.Json;
using Identity.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Identity.IntegrationTests.Hosting;

/// <summary>Verifies the generated OpenAPI document matches enabled HTTP contracts.</summary>
public sealed class ApiOpenApiTests
{
    /// <summary>Verifies every feature operation documents its authentication, headers, responses, and schemas.</summary>
    [Fact]
    public async Task DocumentDescribesEveryFeatureOperationAndItsBoundaryRequirements()
    {
        using var factory = CreateFactory(true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var root = document.RootElement;
        var bearer = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());
        Assert.Equal("JWT", bearer.GetProperty("bearerFormat").GetString());

        Operation[] operations =
        [
            new("/v1/audit-records", "get", ["200"], true, Pagination: true),
            new("/v1/roles", "get", ["200"], true),
            new("/v1/permissions", "get", ["200"], true),
            new("/v1/invitations", "get", ["200"], true, Pagination: true),
            new("/v1/invitations", "post", ["200", "201"], true, Idempotency: true, ETags: ["200", "201"]),
            new("/v1/invitations/{invitationId}/revoke", "post", ["200"], true, Version: true, ETags: ["200"]),
            new("/v1/invitations/accept", "post", ["200"], false),
            new("/v1/memberships", "get", ["200"], true, Pagination: true),
            new("/v1/memberships/{membershipId}", "patch", ["200"], true, Version: true, ETags: ["200"]),
            new("/v1/memberships/{membershipId}", "delete", ["204"], true, Version: true),
            new("/v1/onboarding/organizations", "post", ["201"], false, Idempotency: true),
            new("/v1/organizations", "post", ["200", "201"], false, Idempotency: true, ETags: ["200", "201"]),
            new("/v1/organizations/{organizationId}", "get", ["200"], true, ETags: ["200"]),
            new("/v1/organizations/{organizationId}", "patch", ["200"], true, Version: true, ETags: ["200"]),
            new("/v1/organizations/{organizationId}/archive", "post", ["200"], true, Version: true, ETags: ["200"]),
            new("/v1/organizations/{organizationId}/ownership-transfers", "post", ["200"], true, Version: true, ETags: ["200"]),
            new("/v1/users", "get", ["200"], true, Pagination: true),
            new("/v1/users/{userId}", "get", ["200"], true, ETags: ["200"]),
            new("/v1/users/{userId}", "patch", ["200"], true, Version: true, ETags: ["200"]),
            new("/v1/me", "get", ["200"], false),
            new("/v1/me/organizations", "get", ["200"], false, Pagination: true)
        ];

        var paths = root.GetProperty("paths");
        var documentedOperations = paths.EnumerateObject().Where(path => path.Name.StartsWith("/v1/", StringComparison.Ordinal))
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => $"{operation.Name} {path.Name}"))
            .Order();
        Assert.Equal(operations.Select(operation => $"{operation.Method} {operation.Path}").Order(), documentedOperations);
        foreach (var expected in operations)
        {
            var operation = paths.GetProperty(expected.Path).GetProperty(expected.Method);
            var security = operation.GetProperty("security").EnumerateArray().ToArray();
            Assert.Contains(security, requirement => requirement.TryGetProperty("Bearer", out _));
            AssertParameter(operation, "X-Correlation-Id", "header", true, false);
            AssertParameter(operation, "X-Tenant-Id", "header", expected.Tenant, true);
            AssertParameter(operation, "Idempotency-Key", "header", expected.Idempotency, true);
            AssertParameter(operation, "If-Match", "header", expected.Version, true);
            AssertParameter(operation, "cursor", "query", expected.Pagination, false);
            AssertParameter(operation, "pageSize", "query", expected.Pagination, false);

            var responses = operation.GetProperty("responses");
            Assert.True(responses.TryGetProperty("400", out _));
            Assert.True(responses.TryGetProperty("401", out _), $"{expected.Method} {expected.Path} must document authentication failure.");
            Assert.Equal(expected.Success.Order(), responses.EnumerateObject().Where(response => response.Name.StartsWith('2'))
                .Select(response => response.Name).Order());
            if (expected.Tenant)
            {
                Assert.True(responses.TryGetProperty("403", out _));
                Assert.True(responses.TryGetProperty("404", out _));
            }
            if (expected.Version)
            {
                Assert.True(responses.TryGetProperty("412", out _));
                Assert.True(responses.TryGetProperty("428", out _));
            }
            if (expected.Idempotency) Assert.True(responses.TryGetProperty("409", out _));
            if (!expected.Path.StartsWith("/v1/me", StringComparison.Ordinal)) Assert.True(responses.TryGetProperty("429", out _));
            if (operation.TryGetProperty("requestBody", out _))
            {
                Assert.True(responses.TryGetProperty("413", out _));
                Assert.True(responses.TryGetProperty("415", out _));
            }
            foreach (var status in expected.Success)
            {
                var response = responses.GetProperty(status);
                Assert.True(response.GetProperty("headers").TryGetProperty("X-Correlation-Id", out _));
                if (status != "204")
                    Assert.True(response.GetProperty("content").GetProperty("application/json").TryGetProperty("schema", out _),
                        $"{expected.Method} {expected.Path} {status} must describe its JSON body.");
            }
            if (expected.Success.Contains("204")) Assert.False(responses.TryGetProperty("200", out _));
            foreach (var status in expected.ETags ?? [])
                Assert.True(responses.GetProperty(status).GetProperty("headers").TryGetProperty("ETag", out _));
            if (responses.TryGetProperty("429", out var rateLimited))
                Assert.True(rateLimited.GetProperty("headers").TryGetProperty("Retry-After", out _));
        }

        AssertResponseSchema(paths, "/v1/memberships/{membershipId}", "patch", "ChangeMembershipRoleResponse");
        AssertResponseSchema(paths, "/v1/organizations/{organizationId}", "patch", "UpdateOrganizationResponse");
        var creation = paths.GetProperty("/v1/invitations").GetProperty("post");
        Assert.Equal(128, ParameterSchema(creation, "Idempotency-Key").GetProperty("maxLength").GetInt32());
        Assert.Equal(64, ParameterSchema(creation, "X-Correlation-Id").GetProperty("maxLength").GetInt32());
        var listing = paths.GetProperty("/v1/invitations").GetProperty("get");
        Assert.Equal(43, ParameterSchema(listing, "cursor").GetProperty("maxLength").GetInt32());
        Assert.Equal(1, ParameterSchema(listing, "pageSize").GetProperty("minimum").GetInt32());
        Assert.Equal(100, ParameterSchema(listing, "pageSize").GetProperty("maximum").GetInt32());
    }

    private static JsonElement ParameterSchema(JsonElement operation, string name) => operation.GetProperty("parameters")
        .EnumerateArray().Single(parameter => parameter.GetProperty("name").GetString() == name).GetProperty("schema");

    /// <summary>Verifies disabled invitation routes are omitted from OpenAPI.</summary>
    [Fact]
    public async Task DocumentOmitsInvitationRoutesWhenInvitationsAreDisabled()
    {
        using var factory = CreateFactory(false);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");
        Assert.DoesNotContain(paths.EnumerateObject(), path => path.Name.StartsWith("/v1/invitations", StringComparison.Ordinal));
        Assert.True(paths.TryGetProperty("/v1/organizations", out _));
    }

    /// <summary>Verifies disabling IAM removes feature routes from OpenAPI.</summary>
    [Fact]
    public async Task DocumentOmitsFeatureRoutesWhenIamIsDisabled()
    {
        using var factory = CreateFactory(true, false);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");
        Assert.DoesNotContain(paths.EnumerateObject(), path => path.Name.StartsWith("/v1/", StringComparison.Ordinal));
    }

    private static void AssertParameter(JsonElement operation, string name, string location, bool present, bool required)
    {
        var parameters = operation.TryGetProperty("parameters", out var values) ? values.EnumerateArray().ToArray() : [];
        var matches = parameters.Where(parameter => parameter.GetProperty("name").GetString() == name &&
            parameter.GetProperty("in").GetString() == location).ToArray();
        if (!present)
        {
            Assert.Empty(matches);
            return;
        }

        var match = Assert.Single(matches);
        var actualRequired = match.TryGetProperty("required", out var value) && value.GetBoolean();
        Assert.Equal(required, actualRequired);
    }

    private static void AssertResponseSchema(JsonElement paths, string path, string method, string name)
    {
        var schema = paths.GetProperty(path).GetProperty(method).GetProperty("responses").GetProperty("200")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema");
        Assert.EndsWith($"/{name}", schema.GetProperty("$ref").GetString());
    }

    private static WebApplicationFactory<Program> CreateFactory(bool invitationsEnabled, bool iamEnabled = true) => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Iam:Enabled", iamEnabled.ToString());
        builder.UseSetting("Iam:Issuer", "https://identity.example.invalid/");
        builder.UseSetting("Iam:Audience", "https://api.example.invalid/");
        builder.UseSetting("Iam:Auth0ClientId", "test-client");
        builder.UseSetting("Iam:Auth0ClientSecret", "test-placeholder");
        builder.UseSetting("Iam:TenantMfaClaimNamespace", "https://claims.example.invalid/auth/");
        builder.UseSetting("Iam:TenantMfaAllowedClients:0", "test-client");
        builder.UseSetting("ConnectionStrings:Identity", "Server=127.0.0.1,1;Database=identity;User ID=test;Connect Timeout=1;Encrypt=True;TrustServerCertificate=True");
        builder.UseSetting("Iam:InvitationsEnabled", invitationsEnabled.ToString());
        if (invitationsEnabled)
        {
            builder.UseSetting("Iam:KeyVaultUri", "https://example.vault.azure.net/");
            builder.UseSetting("Iam:KeyVaultInvitationKeySecretName", "invitation-key");
        }
    });

    private sealed record Operation(string Path, string Method, string[] Success, bool Tenant, bool Idempotency = false,
        bool Version = false, bool Pagination = false, string[]? ETags = null);
}
