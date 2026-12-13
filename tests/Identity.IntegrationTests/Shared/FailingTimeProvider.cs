namespace Identity.IntegrationTests.Shared;

/// <summary>Fails while constructing an audit record after a database mutation.</summary>
internal sealed class FailingTimeProvider : TimeProvider
{
    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException("Clock unavailable.");
}
