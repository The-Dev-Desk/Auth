namespace Identity.Contracts.V1.Catalog;

/// <summary>Describes API features enabled for this deployment.</summary>
/// <param name="InvitationsEnabled">Whether invitation endpoints are enabled.</param>
public sealed record CapabilitiesResponse(bool InvitationsEnabled);
