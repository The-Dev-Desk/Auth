namespace Identity.Application.Features.Users.Verification;

/// <summary>Indicates that a verification email could not be submitted for delivery.</summary>
/// <param name="message">A safe description of the failure.</param>
public sealed class VerificationDeliveryException(string message) : Exception(message);
