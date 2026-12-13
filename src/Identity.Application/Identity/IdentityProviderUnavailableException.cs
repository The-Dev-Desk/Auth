namespace Identity.Application.Identity;

/// <summary>Indicates that the identity provider could not complete a request.</summary>
/// <param name="message">A sanitized description of the failure.</param>
public sealed class IdentityProviderUnavailableException(string message) : Exception(message);
