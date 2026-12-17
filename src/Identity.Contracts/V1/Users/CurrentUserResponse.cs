namespace Identity.Contracts.V1.Users;

/// <summary>Contains the current user's profile.</summary>
/// <param name="Id">The user identifier.</param>
/// <param name="Email">The user's email address.</param>
/// <param name="OwnsOrganization">Whether the user owns an active or archived organization.</param>
public sealed record CurrentUserResponse(Guid Id, string Email, bool OwnsOrganization);
