namespace Identity.Contracts.V1.Users;

/// <summary>Contains the current user's profile.</summary>
/// <param name="Id">The user identifier.</param>
/// <param name="DisplayName">The user's display name.</param>
/// <param name="Email">The user's email address.</param>
public sealed record CurrentUserResponse(Guid Id, string DisplayName, string Email);
