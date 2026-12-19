namespace Identity.Application.Features.Users.Current;

/// <summary>Contains an organization available to the current user.</summary>
/// <param name="Id">The organization identifier.</param>
/// <param name="Name">The organization name.</param>
/// <param name="MembershipId">The user's membership identifier.</param>
/// <param name="Role">The user's role code in the organization.</param>
/// <param name="Description">The optional organization description.</param>
/// <param name="MembershipVersion">The current membership version.</param>
public sealed record CurrentUserOrganizationDetails(Guid Id, string Name, Guid MembershipId, string Role, string? Description = null, long? MembershipVersion = null);
