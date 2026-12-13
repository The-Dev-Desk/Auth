namespace Identity.Application.ProviderLogs;

/// <summary>Describes the age of a provider log checkpoint.</summary>
public enum ProviderLogCheckpointState
{
    /// <summary>The checkpoint is within the warning threshold.</summary>
    Current,

    /// <summary>The checkpoint is at or beyond the warning threshold.</summary>
    Stale,

    /// <summary>The checkpoint has a future update time.</summary>
    Future
}
