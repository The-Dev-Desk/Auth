namespace Identity.Application.Identity;

/// <summary>Requests a verification email for a trusted provider identity.</summary>
public interface IVerificationEmailProvider
{
    /// <summary>Requests a provider verification job, without asserting delivery.</summary>
    /// <param name="issuer">The validated issuer.</param>
    /// <param name="subject">The validated subject.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task RequestVerificationAsync(string issuer, string subject, CancellationToken cancellationToken);
}
