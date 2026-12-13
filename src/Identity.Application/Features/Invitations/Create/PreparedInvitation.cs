using Identity.Application.Features.Invitations.Secrets;

namespace Identity.Application.Features.Invitations.Create;

/// <summary>Contains an invitation identifier, token hash and encrypted delivery material.</summary>
/// <param name="InvitationId">The new invitation identifier.</param>
/// <param name="MessageId">The delivery identifier.</param>
/// <param name="TokenHash">The hash of the invitation token.</param>
/// <param name="Secret">The encrypted delivery token.</param>
public sealed record PreparedInvitation(Guid InvitationId, Guid MessageId, byte[] TokenHash, ProtectedInvitationSecret Secret);
