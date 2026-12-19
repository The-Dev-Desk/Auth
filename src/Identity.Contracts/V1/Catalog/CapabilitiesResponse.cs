namespace Identity.Contracts.V1.Catalog;

/// <summary>Describes API features enabled for this deployment.</summary>
/// <param name="InvitationsEnabled">Whether invitation endpoints are enabled.</param>
/// <param name="AccountDeletion">Whether account deletion is available.</param>
/// <param name="OrganizationDeletion">Whether an automatic organization purge worker is active for this database.</param>
/// <param name="SsoSetup">Whether organization SSO setup is available.</param>
/// <param name="DisplayName">Whether account display-name management is enabled.</param>
/// <param name="ManagedVerification">Whether managed verification endpoints are enabled.</param>
/// <param name="OrganizationDescriptions">Whether organization descriptions are supported.</param>
/// <param name="Images">Whether profile photos and organization logos are available.</param>
public sealed record CapabilitiesResponse(bool InvitationsEnabled, bool AccountDeletion = false, bool OrganizationDeletion = false,
    bool SsoSetup = false, bool DisplayName = false, bool ManagedVerification = false, bool OrganizationDescriptions = false,
    bool Images = false);
