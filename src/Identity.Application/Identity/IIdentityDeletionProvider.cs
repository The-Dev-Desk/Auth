namespace Identity.Application.Identity;

/// <summary>Deletes a verified identity from a trusted provider.</summary>
public interface IIdentityDeletionProvider
{
    /// <summary>Deletes the specified provider identity; an already missing identity is considered deleted.</summary>
    /// <param name="issuer">The validated issuer.</param>
    /// <param name="subject">The validated provider-issued subject.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <remarks>This operation does not guarantee session-wide revocation.</remarks>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task DeleteIdentityAsync(string issuer, string subject, CancellationToken cancellationToken);
}
