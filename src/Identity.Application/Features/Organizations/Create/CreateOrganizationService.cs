using Identity.Application.Validation;
using Identity.Domain.Organizations;

namespace Identity.Application.Features.Organizations.Create;

/// <summary>Validates additional organization creation requests.</summary>
/// <param name="store">The store that creates organizations.</param>
public sealed class CreateOrganizationService(IOrganizationCreationStore store)
{
    /// <summary>Creates an organization or replays an idempotent request.</summary>
    /// <param name="issuer">The actor's identity provider issuer.</param>
    /// <param name="subject">The actor's provider-issued subject.</param>
    /// <param name="name">The requested organization name.</param>
    /// <param name="idempotencyKey">The key identifying this request.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The creation result.</returns>
    public Task<OrganizationCreationResult> CreateAsync(string issuer, string subject, string name, string idempotencyKey,
        string correlationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        if (!OrganizationNameRules.IsValid(name))
        {
            throw new ArgumentException("The organization name is invalid.", nameof(name));
        }

        if (!RequestIdentifierValidation.IsValidIdempotencyKey(idempotencyKey))
        {
            throw new ArgumentException("The idempotency key is invalid.", nameof(idempotencyKey));
        }

        RequestIdentifierValidation.ValidateCorrelationId(correlationId);

        return store.CreateAsync(issuer, subject, name.Trim(), idempotencyKey, correlationId, cancellationToken);
    }
}
