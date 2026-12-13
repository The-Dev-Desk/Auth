namespace Identity.Application.Features.Invitations.Create;

/// <summary>Contains the data required to create an invitation.</summary>
/// <param name="Issuer">The actor's identity provider issuer.</param>
/// <param name="Subject">The actor's provider-issued subject.</param>
/// <param name="OrganizationId">The organization issuing the invitation.</param>
/// <param name="Email">The invited email address.</param>
/// <param name="Role">The invited role code.</param>
/// <param name="ExpiresAt">The requested expiration time.</param>
/// <param name="IdempotencyKey">The key identifying this request.</param>
/// <param name="CorrelationId">The audit correlation identifier.</param>
public sealed record CreateInvitationInput(string Issuer, string Subject, Guid OrganizationId, string Email, string Role,
    DateTimeOffset ExpiresAt, string IdempotencyKey, string CorrelationId);
