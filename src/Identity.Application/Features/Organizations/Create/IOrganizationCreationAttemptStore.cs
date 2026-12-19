namespace Identity.Application.Features.Organizations.Create;

/// <summary>Coordinates recoverable creation attempts for a provider identity.</summary>
public interface IOrganizationCreationAttemptStore
{
    /// <summary>Finds the current recoverable attempt.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current attempt, or null.</returns>
    Task<OrganizationCreationAttempt?> FindAsync(string issuer, string subject, CancellationToken cancellationToken);

    /// <summary>Starts an attempt or returns the existing unclosed attempt.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    /// <param name="name">The requested organization name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="description">The optional organization description.</param>
    /// <returns>The current attempt and whether it was started by this request.</returns>
    Task<OrganizationCreationAttemptStartResult> StartAsync(string issuer, string subject, string name, CancellationToken cancellationToken, string? description = null);

    /// <summary>Closes an attempt after review or cancellation.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    /// <param name="key">The attempt identifier.</param>
    /// <param name="completed">Whether the caller reviewed a completed attempt.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether the attempt existed or was already closed.</returns>
    Task<bool> CloseAsync(string issuer, string subject, string key, bool completed, CancellationToken cancellationToken);
}
