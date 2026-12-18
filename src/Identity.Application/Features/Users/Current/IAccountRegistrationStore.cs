using Identity.Application.Identity;

namespace Identity.Application.Features.Users.Current;

/// <summary>Persists an independently registered application account.</summary>
public interface IAccountRegistrationStore
{
    /// <summary>Creates or returns an account for the verified provider identity.</summary>
    /// <param name="profile">The verified provider profile.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The active application account.</returns>
    Task<CurrentUserDetails> RegisterAsync(IdentityProfile profile, string correlationId, CancellationToken cancellationToken);
}
