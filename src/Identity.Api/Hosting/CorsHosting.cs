namespace Identity.Api.Hosting;

/// <summary>Configures the browser-origin policy used by IAM endpoints.</summary>
internal static class CorsHosting
{
    /// <summary>The policy name for configured IAM browser origins.</summary>
    public const string PolicyName = "iam-browser-clients";

    /// <summary>Registers the IAM browser CORS policy when origins are configured.</summary>
    /// <param name="builder">The application builder containing IAM CORS configuration and services.</param>
    /// <returns><see langword="true"/> if the policy was registered; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="InvalidOperationException">The CORS configuration is invalid or IAM is disabled.</exception>
    public static bool ConfigureIamCors(this WebApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection("Iam:CorsOrigins");

        if (!string.IsNullOrEmpty(section.Value))
            throw new InvalidOperationException("Iam:CorsOrigins must be an array of HTTPS origins.");

        var values = section.GetChildren().ToArray();

        if (values.Length == 0)
            return false;

        if (!builder.Configuration.GetValue<bool>("Iam:Enabled"))
            throw new InvalidOperationException("IAM must be enabled to configure CORS origins.");

        if (values.Length > 32)
            throw new InvalidOperationException("At most 32 CORS origins may be configured.");

        var origins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            var origin = value.Value;

            if (string.IsNullOrWhiteSpace(origin) || origin.Length > 512 || origin.Contains('*') ||
                !Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                uri.HostNameType == UriHostNameType.Unknown || !string.IsNullOrEmpty(uri.UserInfo) ||
                !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
                !string.Equals(origin, uri.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal))
                throw new InvalidOperationException("Iam:CorsOrigins must contain canonical HTTPS origins without paths or trailing slashes.");

            if (!origins.Add(origin))
                throw new InvalidOperationException("Iam:CorsOrigins must not contain duplicate origins.");
        }

        builder.Services.AddCors(options => options.AddPolicy(PolicyName, policy => policy
            .WithOrigins([.. origins])
            .WithMethods("GET", "POST", "PATCH", "DELETE")
            .WithHeaders("Authorization", "Content-Type", "Idempotency-Key", "If-Match", "X-Tenant-Id", "X-Correlation-Id")
            .WithExposedHeaders("ETag", "Location", "Retry-After", "X-Correlation-Id")));

        return true;
    }
}
