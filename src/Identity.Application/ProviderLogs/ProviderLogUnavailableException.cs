namespace Identity.Application.ProviderLogs;

/// <summary>Indicates that provider security logs could not be retrieved.</summary>
/// <param name="message">A sanitized description of the failure.</param>
public sealed class ProviderLogUnavailableException(string message) : Exception(message);
