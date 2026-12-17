namespace Identity.Application.Features.Users.Current;

/// <summary>Contains the current user's profile.</summary>
/// <param name="Id">The user identifier.</param>
/// <param name="Email">The user's email address.</param>
/// <param name="OwnsOrganization">Whether the user owns an active or archived organization.</param>
public sealed record CurrentUserDetails(Guid Id, string Email, bool OwnsOrganization);
