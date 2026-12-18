using System.Collections.Concurrent;
using System.Diagnostics;
using Identity.Auth0;
using Identity.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Xunit;

namespace Identity.IntegrationTests.Hosting;

/// <summary>Verifies shared tracing excludes sensitive request activity.</summary>
[Collection(nameof(ServiceDefaultsTelemetryCollection))]
public sealed class ServiceDefaultsTelemetryTests
{
    /// <summary>Verifies sensitive HTTP activity is excluded while ordinary requests remain traceable.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task TracingExcludesSensitiveRequestsAndRetainsOrdinaryRequests()
    {
        var processor = new RecordingProcessor();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(ServiceDefaultsTelemetryTests).Assembly.FullName,
            EnvironmentName = Environments.Development
        });
        builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] = string.Empty;
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddServiceDefaults();
        builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddProcessor(processor));

        await using var app = builder.Build();
        app.MapDefaultEndpoints();
        app.MapGet("/normal", () => "ok");
        app.MapGet("/v10", () => "ok");
        app.MapGet("/v1/{**path}", (string? path) => "ok");
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var normal = await SendAsync(client, "/normal");
        var adjacentVersion = await SendAsync(client, "/v10");
        var iamRoot = await SendAsync(client, "/v1");
        var iam = await SendAsync(client, "/v1/private?secret=example");
        var health = await SendAsync(client, "/health");
        var alive = await SendAsync(client, "/alive");
        var auth0 = await SendAsync(client, "/normal", Auth0IdentityProvider.SensitiveRequestKey, true);
        var sendGrid = await SendAsync(client, "/normal", new HttpRequestOptionsKey<bool>("Identity.SensitiveRequest"), true);
        var notSensitive = await SendAsync(client, "/normal", Auth0IdentityProvider.SensitiveRequestKey, false);
        await app.StopAsync();

        AssertRecorded(processor, normal, ActivityKind.Server, expected: true);
        AssertRecorded(processor, adjacentVersion, ActivityKind.Server, expected: true);
        AssertRecorded(processor, iamRoot, ActivityKind.Server, expected: false);
        AssertRecorded(processor, iam, ActivityKind.Server, expected: false);
        AssertRecorded(processor, health, ActivityKind.Server, expected: false);
        AssertRecorded(processor, alive, ActivityKind.Server, expected: false);
        AssertRecorded(processor, auth0, ActivityKind.Client, expected: false);
        AssertRecorded(processor, sendGrid, ActivityKind.Client, expected: false);
        AssertRecorded(processor, auth0, ActivityKind.Server, expected: true);
        AssertRecorded(processor, sendGrid, ActivityKind.Server, expected: true);
        AssertRecorded(processor, notSensitive, ActivityKind.Client, expected: true);
        AssertRecorded(processor, normal, ActivityKind.Client, expected: true);
        AssertRecorded(processor, iam, ActivityKind.Client, expected: true);
    }

    private static async Task<ActivityTraceId> SendAsync(HttpClient client, string path,
        HttpRequestOptionsKey<bool>? marker = null, bool sensitive = false)
    {
        using var parent = new Activity("telemetry-test")
            .SetIdFormat(ActivityIdFormat.W3C)
            .SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded)
            .Start();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("traceparent", $"00-{parent.TraceId}-{parent.SpanId}-01");
        if (marker.HasValue)
        {
            request.Options.Set(marker.Value, sensitive);
        }

        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        await response.Content.ReadAsStringAsync();
        return parent.TraceId;
    }

    private static void AssertRecorded(RecordingProcessor processor, ActivityTraceId traceId, ActivityKind kind, bool expected)
    {
        Assert.Equal(expected, processor.Activities.Any(activity => activity.TraceId == traceId && activity.Kind == kind));
    }

    private sealed class RecordingProcessor : BaseProcessor<Activity>
    {
        /// <summary>Gets completed activities captured by this processor.</summary>
        public ConcurrentQueue<Activity> Activities { get; } = new();

        /// <inheritdoc />
        public override void OnEnd(Activity data) => Activities.Enqueue(data);
    }
}
