namespace Identity.Application.Features.Memberships;

/// <summary>Contains an organization membership.</summary>
/// <param name="Id">The membership identifier.</param>
/// <param name="UserId">The member's user identifier.</param>
/// <param name="Role">The member's role code.</param>
/// <param name="IsActive">Whether the membership is active.</param>
/// <param name="Version">The membership's concurrency version.</param>
public sealed record MembershipDetails(Guid Id, Guid UserId, string Role, bool IsActive, long Version);
