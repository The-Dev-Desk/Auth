namespace Identity.Application.Features.Organizations.Create;

/// <summary>Describes a recoverable organization creation attempt.</summary>
/// <param name="Key">The stable identifier for the attempt.</param>
/// <param name="OrganizationName">The requested organization name.</param>
/// <param name="Onboarding">Whether the attempt creates the initial application user.</param>
/// <param name="ExpiresAt">The time until which the attempt is recoverable.</param>
/// <param name="OrganizationId">The created organization, if the attempt has committed.</param>
/// <param name="Description">The optional description saved with the attempt.</param>
public sealed record OrganizationCreationAttempt(
    string Key, string OrganizationName, bool Onboarding, DateTimeOffset ExpiresAt, Guid? OrganizationId = null, string? Description = null);

/// <summary>Reports whether a new creation attempt was started.</summary>
/// <param name="Attempt">The current attempt.</param>
/// <param name="Started">Whether this request started the attempt.</param>
public sealed record OrganizationCreationAttemptStartResult(OrganizationCreationAttempt Attempt, bool Started);

/// <summary>Signals that a creation attempt is no longer available for submission.</summary>
public sealed class OrganizationCreationAttemptException : Exception
{
}
