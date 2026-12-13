using Identity.Application.Features.Invitations;
using Identity.Contracts.V1.Invitations;

namespace Identity.Api.Features.Invitations;

/// <summary>Maps invitation projections to API response contracts.</summary>
internal static class InvitationResponseMapping
{
    /// <summary>Converts invitation metadata to its API response.</summary>
    /// <param name="value">The invitation metadata.</param>
    /// <returns>The corresponding invitation response.</returns>
    internal static InvitationResponse ToResponse(this InvitationMetadata value) =>
        new(value.Id, value.Email, value.Role, value.ExpiresAt, value.Status, value.Version);
}
