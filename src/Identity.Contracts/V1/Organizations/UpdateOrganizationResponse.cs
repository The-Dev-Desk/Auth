using System.Text.Json.Serialization;

namespace Identity.Contracts.V1.Organizations;

/// <summary>Contains the organization version after an update.</summary>
/// <param name="Version">The current organization version.</param>
public sealed record UpdateOrganizationResponse([property: JsonPropertyName("version")] long Version);
