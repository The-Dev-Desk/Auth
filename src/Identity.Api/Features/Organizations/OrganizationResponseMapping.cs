using Identity.Application.Features.Organizations;
using Identity.Application.Features.Organizations.Create;
using Identity.Contracts.V1.Organizations;

namespace Identity.Api.Features.Organizations;

/// <summary>Maps organization projections to API response contracts.</summary>
internal static class OrganizationResponseMapping
{
    /// <summary>Converts a newly created organization projection to its API response.</summary>
    /// <param name="value">The created organization projection.</param>
    /// <returns>The corresponding creation response.</returns>
    internal static CreateOrganizationResponse ToResponse(this CreatedOrganization value) =>
        new(value.OrganizationId, value.MembershipId, value.Version);

    /// <summary>Converts organization details to their API response.</summary>
    /// <param name="value">The organization details.</param>
    /// <returns>The corresponding organization response.</returns>
    internal static OrganizationResponse ToResponse(this OrganizationDetails value) =>
        new(value.Id, value.Name, value.Version, value.Description);
}
