namespace Identity.Application.Features.Organizations.Create;

/// <summary>Persists additional organization creation requests.</summary>
public interface IOrganizationCreationStore
{
    /// <summary>Creates an organization or replays an idempotent request.</summary>
    /// <param name="issuer">The actor's identity provider issuer.</param>
    /// <param name="subject">The actor's provider-issued subject.</param>
    /// <param name="name">The requested organization name.</param>
    /// <param name="idempotencyKey">The key identifying this request.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <param name="description">The optional organization description.</param>
    /// <returns>The creation result.</returns>
    Task<OrganizationCreationResult> CreateAsync(string issuer, string subject, string name, string idempotencyKey,
        string correlationId, CancellationToken cancellationToken, string? description = null);
}
