namespace Identity.Application.Features.Onboarding;

/// <summary>Indicates that an idempotency key was reused for a different request.</summary>
public sealed class IdempotencyConflictException() : Exception("The idempotency key was already used for a different request.");
