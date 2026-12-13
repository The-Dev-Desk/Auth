namespace Identity.Application.ProviderLogs;

/// <summary>Indicates that a persisted provider log checkpoint requires investigation.</summary>
public sealed class ProviderLogCheckpointException() : Exception("The persisted provider log checkpoint is invalid and requires operator investigation.");
