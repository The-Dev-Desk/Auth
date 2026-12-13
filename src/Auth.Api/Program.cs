using Auth.Api.Features.Audit;
using Auth.Api.Features.Catalog;
using Auth.Api.Features.Invitations;
using Auth.Api.Features.Memberships;
using Auth.Api.Features.Onboarding;
using Auth.Api.Features.Organizations;
using Auth.Api.Features.Users;
using Auth.Api.Hosting;
using Auth.Api.Middleware;
using Auth.ServiceDefaults;
using OpenTelemetry.Logs;

namespace Auth.Api;

/// <summary>Configures and runs the API host.</summary>
public class Program
{
    /// <summary>Builds and runs the API application.</summary>
    /// <param name="args">Command-line arguments passed to the host builder.</param>
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.Logging.AddFilter<OpenTelemetryLoggerProvider>("Auth.Api.Middleware.SecurityFailureMonitoringMiddleware", LogLevel.None);
        builder.AddServiceDefaults();

        builder.Services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                if (context.HttpContext.Items.TryGetValue(RequestContextMiddleware.CorrelationItemKey, out var correlationId))
                {
                    context.ProblemDetails.Extensions["correlationId"] = correlationId;
                }
            };
        });
        builder.Services.AddAuthorization();
        builder.Services.AddApiOpenApi();
        var trustedProxiesEnabled = builder.ConfigureTrustedProxies();
        var corsEnabled = builder.ConfigureIamCors();
        var iamEnabled = builder.AddIam();
        var managementPort = ProductionHealthHosting.GetManagementPort(builder, iamEnabled);

        var app = builder.Build();

        if (managementPort.HasValue)
            ProductionHealthHosting.UseManagementPortBoundary(app, managementPort.Value);

        if (trustedProxiesEnabled)
            app.UseWhen(context => context.Connection.LocalPort != managementPort, branch => branch.UseForwardedHeaders());

        app.UseExceptionHandler();
        app.UseMiddleware<RequestContextMiddleware>();
        app.UseStatusCodePages();

        app.MapDefaultEndpoints();

        if (managementPort.HasValue)
            ProductionHealthHosting.MapProductionHealthChecks(app);

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
        }

        app.UseWhen(context => context.Connection.LocalPort != managementPort, branch => branch.UseHttpsRedirection());

        app.UseRouting();

        if (iamEnabled)
        {
            app.UseMiddleware<SecurityFailureMonitoringMiddleware>();
            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/v1") && !context.Request.IsHttps)
                {
                    await Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                        type: "urn:auth:errors:https-required", title: "HTTPS required").ExecuteAsync(context);
                    return;
                }

                await next(context);
            });

            if (corsEnabled)
                app.UseWhen(context => context.Request.Path.StartsWithSegments("/v1"), branch => branch.UseCors(CorsHosting.PolicyName));

            app.UseAuthentication();
            app.UseRateLimiter();
            app.MapOnboarding();
            app.MapCurrentUser();
            app.MapOrganizations();
            app.MapOrganizationMutations();
            app.MapCatalog();
            app.MapTenantUsers();
            app.MapMemberships();
            app.MapAudit();

            if (builder.Configuration.GetValue<bool>("Iam:InvitationsEnabled"))
                app.MapInvitations();
        }

        app.UseAuthorization();

        app.Run();
    }
}
