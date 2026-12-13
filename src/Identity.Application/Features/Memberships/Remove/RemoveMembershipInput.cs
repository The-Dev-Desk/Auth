namespace Identity.Application.Features.Memberships.Remove;

/// <summary>Contains the data required to remove a membership.</summary>
/// <param name="Issuer">The actor's identity provider issuer.</param>
/// <param name="Subject">The actor's provider-issued subject.</param>
/// <param name="OrganizationId">The organization containing the membership.</param>
/// <param name="MembershipId">The membership to remove.</param>
/// <param name="ExpectedVersion">The expected membership version.</param>
/// <param name="CorrelationId">The audit correlation identifier.</param>
public sealed record RemoveMembershipInput(string Issuer, string Subject, Guid OrganizationId, Guid MembershipId,
    long ExpectedVersion, string CorrelationId);
