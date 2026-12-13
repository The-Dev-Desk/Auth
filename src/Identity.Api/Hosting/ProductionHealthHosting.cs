using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace Identity.Api.Hosting;

/// <summary>Restricts production health endpoints to the configured management port.</summary>
internal static class ProductionHealthHosting
{
    private static readonly PathString ReadinessPath = new("/health");
    private static readonly PathString LivenessPath = new("/alive");

    /// <summary>Resolves and validates the production health-check management port.</summary>
    /// <param name="builder">The application builder containing health and environment configuration.</param>
    /// <param name="iamEnabled">Whether IAM is enabled for the application.</param>
    /// <returns>The configured management port, or <see langword="null"/> when no separate port is needed.</returns>
    /// <exception cref="InvalidOperationException">Production health checks are enabled without a valid port or IAM.</exception>
    internal static int? GetManagementPort(WebApplicationBuilder builder, bool iamEnabled)
    {
        if (builder.Environment.IsDevelopment())
            return null;

        var port = builder.Configuration.GetValue<int?>("Health:ManagementPort");

        if (!iamEnabled && port is null)
            return null;

        if (!iamEnabled || port is null or < 1 or > 65535)
            throw new InvalidOperationException("Production health checks require IAM and a valid Health:ManagementPort between 1 and 65535.");

        return port;
    }

    /// <summary>Allows health paths only on the management port and other paths only off that port.</summary>
    /// <param name="app">The application whose request pipeline to configure.</param>
    /// <param name="port">The dedicated management port.</param>
    internal static void UseManagementPortBoundary(WebApplication app, int port)
    {
        app.Use(async (context, next) =>
        {
            var managementRequest = context.Connection.LocalPort == port;
            var healthPath = context.Request.Path.StartsWithSegments(ReadinessPath) ||
                context.Request.Path.StartsWithSegments(LivenessPath);

            if (managementRequest != healthPath)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context);
        });
    }

    /// <summary>Maps readiness and liveness health-check endpoints.</summary>
    /// <param name="app">The application on which to map health checks.</param>
    internal static void MapProductionHealthChecks(WebApplication app)
    {
        app.MapHealthChecks(ReadinessPath);
        app.MapHealthChecks(LivenessPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("live")
        });
    }
}
