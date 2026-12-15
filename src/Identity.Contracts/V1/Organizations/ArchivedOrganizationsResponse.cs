namespace Identity.Contracts.V1.Organizations;

/// <summary>A page of archived organizations owned by the current user.</summary>
/// <param name="Items">The organizations in this page.</param>
/// <param name="NextCursor">The continuation cursor, if another page exists.</param>
public sealed record ArchivedOrganizationsResponse(IReadOnlyList<ArchivedOrganizationResponse> Items, string? NextCursor);
