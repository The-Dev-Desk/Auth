namespace Identity.Contracts.V1.Organizations;

/// <summary>Contains the result of an organization ownership transfer.</summary>
/// <param name="Version">The organization's concurrency version after the transfer.</param>
public sealed record TransferOwnershipResponse(long Version);
