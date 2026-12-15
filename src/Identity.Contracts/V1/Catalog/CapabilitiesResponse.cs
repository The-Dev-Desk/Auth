namespace Identity.Contracts.V1.Catalog;

/// <summary>Describes API features enabled for this deployment.</summary>
/// <param name="InvitationsEnabled">Whether invitation endpoints are enabled.</param>
/// <param name="AccountDeletion">Whether account deletion is available.</param>
/// <param name="OrganizationDeletion">Whether an automatic organization purge worker is active for this database.</param>
public sealed record CapabilitiesResponse(bool InvitationsEnabled, bool AccountDeletion = false, bool OrganizationDeletion = false);
