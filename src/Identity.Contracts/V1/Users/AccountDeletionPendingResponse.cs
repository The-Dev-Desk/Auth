namespace Identity.Contracts.V1.Users;

/// <summary>Indicates that a durable account deletion request is pending.</summary>
/// <param name="Status">The request status.</param>
public sealed record AccountDeletionPendingResponse(string Status);
