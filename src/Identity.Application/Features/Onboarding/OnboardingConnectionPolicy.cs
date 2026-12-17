using Identity.Application.Identity;

namespace Identity.Application.Features.Onboarding;

/// <summary>Limits uninvited organization onboarding to the trusted database connection.</summary>
/// <param name="databaseConnection">The environment's database connection name.</param>
public sealed class OnboardingConnectionPolicy(string databaseConnection)
{
    /// <summary>Checks whether the profile can start uninvited onboarding.</summary>
    /// <param name="profile">The provider-validated profile.</param>
    /// <returns>Whether the profile uses the trusted onboarding connection.</returns>
    public bool IsAllowed(IdentityProfile profile) =>
        !string.IsNullOrWhiteSpace(databaseConnection) &&
        string.Equals(profile.Connection, databaseConnection, StringComparison.Ordinal);
}

/// <summary>Indicates that this identity must join through an invitation.</summary>
public sealed class InvitationRequiredException : Exception;
