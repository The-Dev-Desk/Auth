namespace Identity.Application.Features.Invitations.Delivery;

/// <summary>Describes the outcome of an invitation delivery attempt.</summary>
public enum InvitationDeliveryOutcome
{
    /// <summary>The provider accepted the message and delivery state was completed.</summary>
    Sent,

    /// <summary>The delivery was scheduled for retry.</summary>
    RetryScheduled,

    /// <summary>The delivery was marked as failed.</summary>
    DeadLettered,

    /// <summary>The delivery lease was lost before sending.</summary>
    LeaseLost,

    /// <summary>The delivery lease was lost after sending.</summary>
    LeaseLostAfterSend
}
