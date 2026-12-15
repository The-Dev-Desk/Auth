namespace Identity.Application.Identity;

/// <summary>Indicates that a verified email belongs to a different local identity.</summary>
public sealed class EmailAlreadyRegisteredException() : Exception("The verified email is already registered.");
