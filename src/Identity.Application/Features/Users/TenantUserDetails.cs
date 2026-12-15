namespace Identity.Application.Features.Users;

/// <summary>Contains a user's details within an organization.</summary>
/// <param name="Id">The user identifier.</param>
/// <param name="Email">The user's email address.</param>
/// <param name="Status">The user's status.</param>
/// <param name="Version">The membership's concurrency version.</param>
public sealed record TenantUserDetails(Guid Id, string Email, string Status, long Version);
