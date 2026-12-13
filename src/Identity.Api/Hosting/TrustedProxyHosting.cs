using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace Identity.Api.Hosting;

/// <summary>Configures forwarded-header handling from explicitly trusted proxy networks.</summary>
internal static class TrustedProxyHosting
{
    /// <summary>Configures forwarded headers for the configured trusted proxy networks.</summary>
    /// <param name="builder">The application builder containing proxy configuration and services.</param>
    /// <returns><see langword="true"/> if proxy forwarding was configured; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="InvalidOperationException">The proxy configuration is invalid or IAM is disabled.</exception>
    public static bool ConfigureTrustedProxies(this WebApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection("Iam:TrustedProxyNetworks");
        var configured = section.GetChildren().ToArray();

        if (!string.IsNullOrEmpty(section.Value))
            throw new InvalidOperationException("Iam:TrustedProxyNetworks must be an array of CIDR networks.");

        if (configured.Length == 0)
        {
            if (builder.Configuration["Iam:ForwardLimit"] is not null)
                throw new InvalidOperationException("Iam:ForwardLimit requires trusted proxy networks.");

            return false;
        }

        if (!builder.Configuration.GetValue<bool>("Iam:Enabled"))
            throw new InvalidOperationException("IAM must be enabled to configure trusted proxy networks.");

        if (configured.Length > 32)
            throw new InvalidOperationException("At most 32 trusted proxy networks may be configured.");

        var networks = new List<IPNetwork>(configured.Length);
        foreach (var value in configured)
        {
            if (!IPNetwork.TryParse(value.Value, out var network) || network.PrefixLength == 0)
                throw new InvalidOperationException("Iam:TrustedProxyNetworks must contain valid nonzero CIDR networks.");

            networks.Add(network);
        }

        var limit = builder.Configuration.GetValue("Iam:ForwardLimit", 1);

        if (limit is < 1 or > 5)
            throw new InvalidOperationException("Iam:ForwardLimit must be between 1 and 5.");

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = limit;
            options.RequireHeaderSymmetry = true;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var network in networks) options.KnownIPNetworks.Add(network);
        });

        return true;
    }
}
