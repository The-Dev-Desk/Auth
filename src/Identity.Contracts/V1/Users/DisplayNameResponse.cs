namespace Identity.Contracts.V1.Users;

/// <summary>Contains the current user's provider-stored display name.</summary>
/// <param name="DisplayName">The user-controlled name, or null when unset.</param>
public sealed record DisplayNameResponse(string? DisplayName);
