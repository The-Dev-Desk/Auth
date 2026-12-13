using Auth.Application.Features.Onboarding;
using Auth.Contracts.V1.Onboarding;

namespace Auth.Api.Features.Onboarding;

/// <summary>Maps onboarding results to API response contracts.</summary>
internal static class OnboardingResponseMapping
{
    /// <summary>Converts an onboarding result to its API response.</summary>
    /// <param name="value">The onboarding result.</param>
    /// <returns>The corresponding organization-creation response.</returns>
    internal static CreateOrganizationResponse ToResponse(this OnboardingResult value) =>
        new(value.UserId, value.OrganizationId, value.MembershipId);
}
