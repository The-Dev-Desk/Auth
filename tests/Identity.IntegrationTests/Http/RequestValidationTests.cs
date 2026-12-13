using Identity.Api.Http;
using Identity.Api.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Identity.IntegrationTests.Http;

/// <summary>Tests HTTP-boundary validation rules for organization names and request identifiers.</summary>
public sealed class RequestValidationTests
{
    /// <summary>Preserves the specified organization-name whitespace and control-character rules.</summary>
    /// <param name="name">The name value to validate.</param>
    /// <param name="expected">Whether the value is expected to be valid.</param>
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Example", true)]
    [InlineData(" Example ", true)]
    [InlineData("Example\n", false)]
    [InlineData("\tExample", false)]
    public void OrganizationNameValidationPreservesWhitespaceAndControlCharacterRules(string? name, bool expected)
    {
        Assert.Equal(expected, RequestValidation.IsValidOrganizationName(name));
    }

    /// <summary>Measures organization-name length after trimming surrounding whitespace.</summary>
    [Fact]
    public void OrganizationNameLengthIsMeasuredAfterTrimming()
    {
        Assert.True(RequestValidation.IsValidOrganizationName(new string('a', 200)));
        Assert.True(RequestValidation.IsValidOrganizationName($" {new string('a', 200)} "));
        Assert.False(RequestValidation.IsValidOrganizationName(new string('a', 201)));
    }

    /// <summary>Applies request identifier character rules to idempotency and correlation identifiers.</summary>
    /// <param name="value">The identifier value to validate.</param>
    /// <param name="expected">Whether the value is expected to be valid.</param>
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("aZ09-_.", true)]
    [InlineData("bad key", false)]
    [InlineData("a/b", false)]
    [InlineData("é", false)]
    [InlineData("a\n", false)]
    public void RequestIdentifierRulesAreAppliedAtHttpBoundary(string? value, bool expected)
    {
        var context = new DefaultHttpContext();
        if (value is not null) context.Request.Headers["Idempotency-Key"] = value;

        Assert.Equal(expected, RequestValidation.TryIdempotencyKey(context, out _));
        Assert.Equal(expected, RequestContextMiddleware.IsValidCorrelationId(value));
    }

    /// <summary>Enforces identifier header length limits and rejects multiple idempotency-key values.</summary>
    [Fact]
    public void IdentifierHeadersRetainTheirLengthAndMultiplicityRules()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["Idempotency-Key"] = new string('a', 128);
        Assert.True(RequestValidation.TryIdempotencyKey(context, out _));
        context.Request.Headers["Idempotency-Key"] = new string('a', 129);
        Assert.False(RequestValidation.TryIdempotencyKey(context, out _));
        context.Request.Headers["Idempotency-Key"] = new StringValues(["first", "second"]);
        Assert.False(RequestValidation.TryIdempotencyKey(context, out var key));
        Assert.Null(key);
        Assert.True(RequestContextMiddleware.IsValidCorrelationId(new string('a', 64)));
        Assert.False(RequestContextMiddleware.IsValidCorrelationId(new string('a', 65)));
    }
}
