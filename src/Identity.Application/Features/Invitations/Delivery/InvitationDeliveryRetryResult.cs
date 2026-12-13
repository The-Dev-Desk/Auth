namespace Identity.Application.Features.Invitations.Delivery;

/// <summary>Describes the result of a delivery retry request.</summary>
public enum InvitationDeliveryRetryResult
{
    /// <summary>The delivery was scheduled for retry.</summary>
    Scheduled,

    /// <summary>The delivery was marked as failed.</summary>
    DeadLettered,

    /// <summary>The delivery lease is no longer held.</summary>
    LeaseLost
}
