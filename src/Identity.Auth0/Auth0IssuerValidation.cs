namespace Identity.Auth0;

/// <summary>Checks that Auth0 issuers are HTTPS origins ending in a slash.</summary>
internal static class Auth0IssuerValidation
{
    /// <summary>Validates the issuer origin without allowing credentials, query strings, or fragments.</summary>
    /// <param name="issuer">The issuer to validate.</param>
    /// <returns>Whether the issuer is a valid HTTPS origin.</returns>
    internal static bool IsValid(string? issuer) =>
        issuer is not null && Uri.TryCreate(issuer, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.AbsolutePath == "/" &&
        string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) &&
        string.IsNullOrEmpty(uri.UserInfo) && issuer.EndsWith('/');
}
