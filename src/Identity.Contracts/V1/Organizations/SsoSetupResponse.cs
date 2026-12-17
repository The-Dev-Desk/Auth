namespace Identity.Contracts.V1.Organizations;

/// <summary>Contains a sensitive Auth0 setup link for an organization administrator.</summary>
public sealed record SsoSetupResponse(string Ticket);
