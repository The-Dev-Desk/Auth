namespace Identity.Application.Features.Onboarding;

/// <summary>Indicates that the external identity is already registered.</summary>
public sealed class IdentityAlreadyRegisteredException() : Exception("The external identity is already registered.");
