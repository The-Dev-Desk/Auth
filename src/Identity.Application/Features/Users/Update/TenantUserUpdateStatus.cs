namespace Identity.Application.Features.Users.Update;

/// <summary>Describes the outcome of a tenant user update.</summary>
public enum TenantUserUpdateStatus
{
    /// <summary>The tenant user was updated.</summary>
    Updated,

    /// <summary>The requested value was already present.</summary>
    Unchanged,

    /// <summary>The tenant user or organization is inaccessible.</summary>
    Inaccessible,

    /// <summary>The actor lacks permission for the update.</summary>
    Forbidden,

    /// <summary>The expected version does not match.</summary>
    PreconditionFailed
}
