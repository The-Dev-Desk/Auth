namespace Identity.Contracts.V1.Users;

/// <summary>Requests a change to the current user's display name.</summary>
/// <param name="DisplayName">The desired display name.</param>
public sealed record UpdateDisplayNameRequest(string? DisplayName);
