namespace Identity.Application.Features.Invitations.Delivery;

/// <summary>Identifies a leased invitation delivery attempt.</summary>
/// <param name="messageId">The delivery message identifier.</param>
/// <param name="organizationId">The owning organization identifier.</param>
/// <param name="invitationId">The invitation identifier.</param>
/// <param name="leaseOwner">The lease's fencing identifier.</param>
/// <param name="attempts">The number of delivery attempts.</param>
public sealed class LeasedInvitationDelivery(Guid messageId, Guid organizationId, Guid invitationId, string leaseOwner, int attempts)
{
    /// <summary>Gets the delivery message identifier.</summary>
    public Guid MessageId { get; } = messageId;

    /// <summary>Gets the owning organization identifier.</summary>
    public Guid OrganizationId { get; } = organizationId;

    /// <summary>Gets the invitation identifier.</summary>
    public Guid InvitationId { get; } = invitationId;

    /// <summary>Gets the lease's fencing identifier.</summary>
    public string LeaseOwner { get; } = leaseOwner;

    /// <summary>Gets the number of delivery attempts.</summary>
    public int Attempts { get; } = attempts;
}
