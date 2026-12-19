using Identity.Application.Features.Users;
using Identity.Application.Features.Users.Current;
using Identity.Contracts.V1.Users;

namespace Identity.Api.Features.Users;

/// <summary>Maps user projections to API response contracts.</summary>
internal static class UserResponseMapping
{
    /// <summary>Converts current-user details to their API response.</summary>
    /// <param name="value">The current-user details.</param>
    /// <returns>The corresponding current-user response.</returns>
    internal static CurrentUserResponse ToResponse(this CurrentUserDetails value) =>
        new(value.Id, value.Email, value.OwnsOrganization);

    /// <summary>Converts current-user organization details to their API response.</summary>
    /// <param name="value">The organization details.</param>
    /// <returns>The corresponding current-user organization response.</returns>
    internal static CurrentUserOrganization ToResponse(this CurrentUserOrganizationDetails value) =>
        new(value.Id, value.Name, value.MembershipId, value.Role, value.Description, value.MembershipVersion);

    /// <summary>Converts tenant user details to their API response.</summary>
    /// <param name="value">The tenant user details.</param>
    /// <returns>The corresponding tenant user response.</returns>
    internal static TenantUserResponse ToResponse(this TenantUserDetails value) =>
        new(value.Id, value.Email, value.Status, value.Version);
}
