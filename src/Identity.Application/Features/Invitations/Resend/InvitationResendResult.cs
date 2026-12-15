namespace Identity.Application.Features.Invitations.Resend;

/// <summary>Contains an invitation resend outcome and its resulting metadata.</summary>
/// <param name="Status">The resend outcome.</param>
/// <param name="Invitation">The queued or replayed invitation metadata.</param>
public sealed record InvitationResendResult(InvitationResendStatus Status, InvitationMetadata? Invitation = null);
