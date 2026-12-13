namespace Identity.Application.Features.Organizations.Create;

/// <summary>Describes the outcome of an additional organization creation request.</summary>
public enum OrganizationCreationStatus
{
    /// <summary>The organization was created.</summary>
    Created,

    /// <summary>A previous result was replayed.</summary>
    Replayed,

    /// <summary>The actor is inaccessible.</summary>
    Inaccessible,

    /// <summary>The idempotency key was used for a different request.</summary>
    IdempotencyConflict
}
