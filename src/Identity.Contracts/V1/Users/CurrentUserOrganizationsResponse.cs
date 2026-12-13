namespace Identity.Contracts.V1.Users;

/// <summary>Contains a page of organizations available to the current user.</summary>
/// <param name="Items">The organizations in the page.</param>
/// <param name="NextCursor">The cursor for the next page, or <see langword="null"/> when there is no next page.</param>
public sealed record CurrentUserOrganizationsResponse(IReadOnlyList<CurrentUserOrganization> Items, string? NextCursor);
