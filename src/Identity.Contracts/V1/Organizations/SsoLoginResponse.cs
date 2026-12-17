namespace Identity.Contracts.V1.Organizations;

/// <summary>Contains the active connection for an organization's SSO sign-in.</summary>
/// <param name="Connection">The identity provider connection.</param>
public sealed record SsoLoginResponse(string Connection);
