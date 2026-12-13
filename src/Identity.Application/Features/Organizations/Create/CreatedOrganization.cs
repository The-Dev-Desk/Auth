namespace Identity.Application.Features.Organizations.Create;

/// <summary>Identifies a created organization and its owner's membership.</summary>
/// <param name="OrganizationId">The created organization identifier.</param>
/// <param name="MembershipId">The owner's membership identifier.</param>
/// <param name="Version">The organization's concurrency version.</param>
public sealed record CreatedOrganization(Guid OrganizationId, Guid MembershipId, long Version);
