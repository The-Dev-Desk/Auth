namespace Identity.Application.Features.Organizations.TransferOwnership;

/// <summary>Contains the result of an ownership transfer.</summary>
/// <param name="Status">The transfer outcome.</param>
/// <param name="Version">The resulting organization version, when available.</param>
public sealed record OwnershipTransferResult(OwnershipTransferStatus Status, long? Version = null);
