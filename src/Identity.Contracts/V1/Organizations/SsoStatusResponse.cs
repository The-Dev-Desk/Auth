namespace Identity.Contracts.V1.Organizations;

/// <summary>Reports the application-owned SSO connection status.</summary>
/// <param name="Status">The application-owned connection status.</param>
public sealed record SsoStatusResponse(string Status);
