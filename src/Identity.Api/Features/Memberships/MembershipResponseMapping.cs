using Identity.Application.Features.Memberships;
using Identity.Contracts.V1.Memberships;

namespace Identity.Api.Features.Memberships;

/// <summary>Maps membership projections to API response contracts.</summary>
internal static class MembershipResponseMapping
{
    /// <summary>Converts membership details to their API response.</summary>
    /// <param name="value">The membership details.</param>
    /// <returns>The corresponding membership response.</returns>
    internal static MembershipResponse ToResponse(this MembershipDetails value) =>
        new(value.Id, value.UserId, value.Role, value.IsActive, value.Version);
}
