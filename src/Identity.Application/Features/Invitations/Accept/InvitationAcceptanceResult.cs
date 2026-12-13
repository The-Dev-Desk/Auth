namespace Identity.Application.Features.Invitations.Accept;

/// <summary>Contains the result of an invitation acceptance request.</summary>
/// <param name="Status">The acceptance outcome.</param>
/// <param name="OrganizationId">The organization identifier, when available.</param>
/// <param name="UserId">The accepted user's identifier, when available.</param>
public sealed record InvitationAcceptanceResult(InvitationAcceptanceStatus Status, Guid? OrganizationId = null, Guid? UserId = null);
