namespace Identity.Application.ProviderLogs;

/// <summary>Validates provider log checkpoint URLs and compares their cursor positions.</summary>
public interface IProviderLogUrlValidator
{
    /// <summary>Validates a checkpoint URL against the configured provider issuer.</summary>
    /// <param name="issuer">The configured provider issuer.</param>
    /// <param name="url">The checkpoint URL to validate.</param>
    /// <returns>The validated checkpoint URI.</returns>
    /// <exception cref="ArgumentException">The issuer or checkpoint URL is invalid.</exception>
    Uri Validate(string issuer, string url);

    /// <summary>Validates both URLs and determines whether they identify the same provider cursor.</summary>
    /// <param name="issuer">The configured provider issuer.</param>
    /// <param name="firstUrl">The first checkpoint URL.</param>
    /// <param name="secondUrl">The second checkpoint URL.</param>
    /// <returns><see langword="true"/> when the provider cursors are equal.</returns>
    /// <exception cref="ArgumentException">The issuer or either checkpoint URL is invalid.</exception>
    bool SamePosition(string issuer, string firstUrl, string secondUrl);
}
