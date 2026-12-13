using Xunit;

namespace Identity.IntegrationTests.Hosting;

/// <summary>Serializes telemetry tests that share process-wide instrumentation.</summary>
[CollectionDefinition(nameof(ServiceDefaultsTelemetryCollection), DisableParallelization = true)]
public sealed class ServiceDefaultsTelemetryCollection;
