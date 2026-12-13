using Identity.Domain.Organizations;
using Xunit;

namespace Identity.UnitTests.Features.Organizations;

/// <summary>Verifies organization name validation and length rules.</summary>
public sealed class OrganizationNameRulesTests
{
    /// <summary>Checks valid names and rejects blank or control-character inputs.</summary>
    /// <param name="name">The name to validate.</param>
    /// <param name="expected">The expected validity result.</param>
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Acme", true)]
    [InlineData(" Acme ", true)]
    [InlineData("Acme\nInc", false)]
    [InlineData("\tAcme", false)]
    public void IsValidUsesTheOrganizationNameRule(string? name, bool expected) =>
        Assert.Equal(expected, OrganizationNameRules.IsValid(name));

    /// <summary>Verifies that the maximum length applies after trimming.</summary>
    [Fact]
    public void IsValidMeasuresTheTrimmedName()
    {
        Assert.True(OrganizationNameRules.IsValid(new string('a', 200)));
        Assert.True(OrganizationNameRules.IsValid($" {new string('a', 200)} "));
        Assert.False(OrganizationNameRules.IsValid(new string('a', 201)));
    }
}
