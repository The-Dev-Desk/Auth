namespace Identity.Application.Features.Organizations.Recovery;

/// <summary>An archived organization available for recovery.</summary>
/// <param name="Id">The organization identifier.</param>
/// <param name="Name">The organization name.</param>
/// <param name="Version">The concurrency version.</param>
public sealed record ArchivedOrganization(Guid Id, string Name, long Version);
