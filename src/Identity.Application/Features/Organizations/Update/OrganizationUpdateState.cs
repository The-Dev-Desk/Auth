namespace Identity.Application.Features.Organizations.Update;

/// <summary>Contains locked organization state required for an update and its audit.</summary>
/// <param name="Id">The organization identifier.</param>
/// <param name="Name">The current name.</param>
/// <param name="Status">The current status.</param>
/// <param name="Version">The current concurrency version.</param>
public sealed record OrganizationUpdateState(Guid Id, string Name, string Status, long Version);
