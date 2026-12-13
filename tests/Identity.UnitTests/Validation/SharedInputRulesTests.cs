using Identity.Application.Features.Organizations.TransferOwnership;
using Identity.Application.Features.Users.Update;
using Identity.Application.Validation;
using Xunit;

namespace Identity.UnitTests.Validation;

/// <summary>Verifies shared text and request identifier validation rules.</summary>
public sealed class SharedInputRulesTests
{
    /// <summary>Checks display name and transfer reason rules reject blank or control-character values.</summary>
    /// <param name="value">The text value to validate.</param>
    /// <param name="expected">The expected validity result.</param>
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Example", true)]
    [InlineData(" Example ", true)]
    [InlineData("Example\n", false)]
    [InlineData("\tExample", false)]
    public void TextRulesRetainWhitespaceAndControlCharacterBehavior(string? value, bool expected)
    {
        Assert.Equal(expected, TenantUserDisplayNameRules.IsValid(value));
        Assert.Equal(expected, OwnershipTransferReasonRules.IsValid(value));
    }

    /// <summary>Checks text length limits are measured after trimming.</summary>
    [Fact]
    public void TextRulesMeasureTheTrimmedValue()
    {
        Assert.True(TenantUserDisplayNameRules.IsValid($" {new string('a', 200)} "));
        Assert.False(TenantUserDisplayNameRules.IsValid(new string('a', 201)));
        Assert.True(OwnershipTransferReasonRules.IsValid($" {new string('a', 1000)} "));
        Assert.False(OwnershipTransferReasonRules.IsValid(new string('a', 1001)));
    }

    /// <summary>Checks identifier-specific length limits and the shared ASCII character set.</summary>
    [Fact]
    public void IdentifiersUseTheirOwnLengthLimitsAndTheSameAsciiAlphabet()
    {
        Assert.True(RequestIdentifierValidation.IsValidCorrelationId(new string('a', 64)));
        Assert.False(RequestIdentifierValidation.IsValidCorrelationId(new string('a', 65)));
        Assert.True(RequestIdentifierValidation.IsValidIdempotencyKey(new string('a', 128)));
        Assert.False(RequestIdentifierValidation.IsValidIdempotencyKey(new string('a', 129)));
        foreach (var value in new string?[] { null, "", "bad key", "a/b", "é", "a\n" })
        {
            Assert.False(RequestIdentifierValidation.IsValidCorrelationId(value));
            Assert.False(RequestIdentifierValidation.IsValidIdempotencyKey(value));
        }

        Assert.True(RequestIdentifierValidation.IsValidCorrelationId("aZ09-_."));
        Assert.True(RequestIdentifierValidation.IsValidIdempotencyKey("aZ09-_."));
    }
}
