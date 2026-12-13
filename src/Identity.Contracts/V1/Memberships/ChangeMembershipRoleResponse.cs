using System.Text.Json.Serialization;

namespace Identity.Contracts.V1.Memberships;

/// <summary>Contains the membership version after a role change.</summary>
/// <param name="Version">The current membership version.</param>
public sealed record ChangeMembershipRoleResponse([property: JsonPropertyName("version")] long Version);
