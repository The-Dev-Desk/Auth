namespace Identity.Application.Features.Invitations.Resend;

/// <summary>Identifies an authorized, versioned invitation resend request.</summary>
/// <param name="Issuer">The actor's provider issuer.</param>
/// <param name="Subject">The actor's provider subject.</param>
/// <param name="OrganizationId">The issuing organization.</param>
/// <param name="InvitationId">The invitation to resend.</param>
/// <param name="ExpectedVersion">The version supplied by the caller.</param>
/// <param name="IdempotencyKey">The client-generated replay key.</param>
/// <param name="CorrelationId">The audit correlation identifier.</param>
public sealed record InvitationResendInput(string Issuer, string Subject, Guid OrganizationId, Guid InvitationId,
    long ExpectedVersion, string IdempotencyKey, string CorrelationId);
