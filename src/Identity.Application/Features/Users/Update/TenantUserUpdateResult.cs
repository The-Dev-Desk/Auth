namespace Identity.Application.Features.Users.Update;

/// <summary>Contains the outcome of a tenant user update.</summary>
/// <param name="Status">The operation outcome.</param>
/// <param name="User">The updated tenant user, when available.</param>
public sealed record TenantUserUpdateResult(TenantUserUpdateStatus Status, TenantUserDetails? User = null);
