namespace Identity.Application.Features.Users.Update;

/// <summary>Contains the locked tenant user state needed for an update.</summary>
/// <param name="Id">The user identifier.</param>
/// <param name="DisplayName">The current tenant display name, if set.</param>
/// <param name="Email">The user's email.</param>
/// <param name="Status">The user's status.</param>
/// <param name="Version">The membership version.</param>
public sealed record TenantUserUpdateState(Guid Id, string? DisplayName, string Email, string Status, long Version);
