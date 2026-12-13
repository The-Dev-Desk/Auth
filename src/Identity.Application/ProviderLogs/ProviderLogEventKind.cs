namespace Identity.Application.ProviderLogs;

/// <summary>Identifies the provider-neutral security event category.</summary>
public enum ProviderLogEventKind
{
    /// <summary>An event that does not produce a login audit record.</summary>
    Other,

    /// <summary>A successful login.</summary>
    LoginSucceeded,

    /// <summary>A failed login.</summary>
    LoginFailed
}
