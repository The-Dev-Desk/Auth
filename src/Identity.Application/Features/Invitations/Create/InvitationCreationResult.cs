namespace Identity.Application.Features.Invitations.Create;

/// <summary>Contains the result of an invitation creation request.</summary>
/// <param name="Status">The creation outcome.</param>
/// <param name="Invitation">The created or replayed invitation, when available.</param>
public sealed record InvitationCreationResult(InvitationCreationStatus Status, InvitationMetadata? Invitation = null);
