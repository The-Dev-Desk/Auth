using Identity.Application.ProviderLogs;

namespace Identity.Auth0;

/// <summary>Validates Auth0 log checkpoint URLs and compares their cursor positions.</summary>
public sealed class Auth0ProviderLogUrlValidator : IProviderLogUrlValidator
{
    /// <inheritdoc />
    public Uri Validate(string issuer, string url)
    {
        if (string.IsNullOrWhiteSpace(issuer) || issuer.Length > 512 ||
            !Uri.TryCreate(issuer, UriKind.Absolute, out var origin) || origin.Scheme != Uri.UriSchemeHttps ||
            origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0 || origin.UserInfo.Length != 0 ||
            !issuer.EndsWith('/'))
        {
            throw new ArgumentException("The provider issuer must be an HTTPS origin ending in a slash.", nameof(issuer));
        }

        if (string.IsNullOrWhiteSpace(url) || url.Length > 2048 || !Uri.TryCreate(url, UriKind.Absolute, out var next) ||
            next.Scheme != Uri.UriSchemeHttps || !string.Equals(next.IdnHost, origin.IdnHost, StringComparison.OrdinalIgnoreCase) ||
            next.Port != origin.Port || next.AbsolutePath != "/api/v2/logs" || next.UserInfo.Length != 0 || next.Fragment.Length != 0 || next.Query.Length == 0)
        {
            throw new ArgumentException("The provider log checkpoint must be an HTTPS log endpoint on the configured issuer.", nameof(url));
        }

        var parameters = next.Query[1..].Split('&')
            .Select(part => part.Split('=', 2)).ToArray();
        var checkpoints = parameters.Where(part => part[0] == "from").ToArray();
        var limits = parameters.Where(part => part[0] == "take").ToArray();

        if (parameters.Length != 2 || checkpoints.Length != 1 || checkpoints[0].Length != 2 ||
            string.IsNullOrWhiteSpace(Uri.UnescapeDataString(checkpoints[0][1].Replace('+', ' '))) ||
            limits.Length != 1 || limits[0].Length != 2 || limits[0][1].Length == 0 || !limits[0][1].All(char.IsAsciiDigit) ||
            !int.TryParse(limits[0][1], out var take) || take is < 1 or > 100)
        {
            throw new ArgumentException("The provider log checkpoint must contain one nonempty from value and a take value from 1 to 100.", nameof(url));
        }

        return next;
    }

    /// <inheritdoc />
    public bool SamePosition(string issuer, string firstUrl, string secondUrl)
    {
        static string Cursor(Uri uri)
        {
            var value = uri.Query[1..].Split('&').Select(part => part.Split('=', 2)).Single(part => part[0] == "from")[1];

            return Uri.UnescapeDataString(value.Replace('+', ' '));
        }

        return string.Equals(Cursor(Validate(issuer, firstUrl)), Cursor(Validate(issuer, secondUrl)), StringComparison.Ordinal);
    }
}
