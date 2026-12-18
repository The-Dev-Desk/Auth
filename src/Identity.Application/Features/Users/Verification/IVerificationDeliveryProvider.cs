namespace Identity.Application.Features.Users.Verification;

/// <summary>Delivers an application-managed verification link.</summary>
public interface IVerificationDeliveryProvider
{
    /// <summary>Requests delivery of a verification email.</summary>
    /// <param name="email">The trusted provider email.</param>
    /// <param name="link">The HTTPS verification link.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task SendAsync(string email, Uri link, CancellationToken cancellationToken);
}
