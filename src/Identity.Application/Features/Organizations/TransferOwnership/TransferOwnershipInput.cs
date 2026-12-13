namespace Identity.Application.Features.Organizations.TransferOwnership;

/// <summary>Contains the data required to transfer organization ownership.</summary>
/// <param name="Issuer">The actor's identity provider issuer.</param>
/// <param name="Subject">The actor's provider-issued subject.</param>
/// <param name="OrganizationId">The organization whose ownership is transferred.</param>
/// <param name="TargetUserId">The proposed new owner's identifier.</param>
/// <param name="ExpectedVersion">The expected organization version.</param>
/// <param name="Reason">The reason recorded for the transfer.</param>
/// <param name="CorrelationId">The audit correlation identifier.</param>
public sealed record TransferOwnershipInput(string Issuer, string Subject, Guid OrganizationId, Guid TargetUserId,
    long ExpectedVersion, string Reason, string CorrelationId);
