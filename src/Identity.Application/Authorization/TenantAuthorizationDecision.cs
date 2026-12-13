namespace Identity.Application.Authorization;

/// <summary>Describes the outcome of a tenant authorization check.</summary>
public enum TenantAuthorizationDecision
{
    /// <summary>The identity has access and the requested permission.</summary>
    Granted,

    /// <summary>The tenant or active membership is inaccessible to the identity.</summary>
    Inaccessible,

    /// <summary>The identity lacks the requested permission.</summary>
    Forbidden
}
