using Identity.Application.Identity;

namespace Identity.Application.Features.Onboarding;

/// <summary>Persists initial user and organization onboarding.</summary>
public interface IOnboardingStore
{
    /// <summary>Creates or replays an initial organization onboarding request.</summary>
    /// <param name="profile">The verified provider identity profile.</param>
    /// <param name="organizationName">The organization name.</param>
    /// <param name="idempotencyKey">The key identifying this request.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <param name="description">The optional organization description.</param>
    /// <returns>The created or replayed onboarding result.</returns>
    Task<OnboardingResult> CreateAsync(IdentityProfile profile, string organizationName, string idempotencyKey, string correlationId, CancellationToken cancellationToken, string? description = null);
}
