namespace Identity.Application.Identity;

/// <summary>Indicates that the identity provider has not verified the email address.</summary>
public sealed class IdentityNotVerifiedException() : Exception("The identity provider has not verified the email address.");
