namespace Identity.Contracts.V1.Organizations;

/// <summary>An archived organization owned by the current user.</summary>
/// <param name="Id">The organization identifier.</param>
/// <param name="Name">The organization name.</param>
/// <param name="Version">The concurrency version.</param>
public sealed record ArchivedOrganizationResponse(Guid Id, string Name, long Version);
