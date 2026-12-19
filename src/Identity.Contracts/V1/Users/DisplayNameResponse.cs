namespace Identity.Contracts.V1.Users;

/// <summary>Contains the current user's locally stored display name.</summary>
/// <param name="DisplayName">The user-controlled name, or null when unset.</param>
public sealed record DisplayNameResponse(string? DisplayName);
