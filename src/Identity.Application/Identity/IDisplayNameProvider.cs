namespace Identity.Application.Identity;

/// <summary>Reads and updates a provider identity's user-controlled display name.</summary>
public interface IDisplayNameProvider
{
    /// <summary>Reads the display name for a trusted provider identity.</summary>
    /// <param name="issuer">The authenticated identity's issuer.</param>
    /// <param name="subject">The authenticated identity's provider subject.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The user-controlled display name, or null if none has been set.</returns>
    Task<string?> GetDisplayNameAsync(string issuer, string subject, CancellationToken cancellationToken);

    /// <summary>Updates the display name for a trusted provider identity.</summary>
    /// <param name="issuer">The authenticated identity's issuer.</param>
    /// <param name="subject">The authenticated identity's provider subject.</param>
    /// <param name="displayName">The validated display name.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task SetDisplayNameAsync(string issuer, string subject, string displayName, CancellationToken cancellationToken);
}
