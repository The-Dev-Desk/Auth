namespace Identity.Contracts.V1.Users;

/// <summary>Requests a tenant-specific user display name update.</summary>
/// <param name="DisplayName">The requested tenant display name.</param>
public sealed record UpdateTenantUserRequest(string DisplayName);
