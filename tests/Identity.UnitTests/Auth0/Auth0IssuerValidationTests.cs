using System.Reflection;
using Identity.Auth0;
using Xunit;

namespace Identity.UnitTests.Auth0;

/// <summary>Verifies shared Auth0 issuer validation and implementation visibility.</summary>
public sealed class Auth0IssuerValidationTests
{
    /// <summary>Checks both issuer consumers reject invalid origins with their respective errors.</summary>
    /// <param name="issuer">The invalid issuer to test.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("identity.example.invalid/")]
    [InlineData("http://identity.example.invalid/")]
    [InlineData("https://identity.example.invalid")]
    [InlineData("https://identity.example.invalid/path/")]
    [InlineData("https://user@identity.example.invalid/")]
    [InlineData("https://identity.example.invalid/?query=1")]
    [InlineData("https://identity.example.invalid/#fragment")]
    public void BothConsumersRejectInvalidIssuersWithTheirOriginalErrors(string? issuer)
    {
        var settings = Assert.Throws<ArgumentException>(() => new Auth0Settings(issuer!, "client", "secret"));
        var evidence = Assert.Throws<ArgumentException>(() => new Auth0StepUpEvidence(issuer!, "https://claims.example.invalid/", ["client"], TimeProvider.System));

        Assert.Equal("issuer", settings.ParamName);
        Assert.Equal(new ArgumentException("The Auth0 issuer must be an HTTPS origin ending in a slash.", nameof(issuer)).Message, settings.Message);
        Assert.Equal("issuer", evidence.ParamName);
        Assert.Equal(new ArgumentException("The issuer must be an HTTPS origin ending in a slash.", nameof(issuer)).Message, evidence.Message);
    }

    /// <summary>Checks both consumers accept valid HTTPS issuer origins.</summary>
    /// <param name="issuer">The valid issuer to test.</param>
    [Theory]
    [InlineData("https://identity.example.invalid/")]
    [InlineData("https://identity.example.invalid:8443/")]
    public void BothConsumersAcceptValidIssuerOrigins(string issuer)
    {
        var settings = new Auth0Settings(issuer, "client", "secret");
        var evidence = new Auth0StepUpEvidence(issuer, "https://claims.example.invalid/", ["client"], TimeProvider.System);

        Assert.Equal(issuer, settings.Issuer);
        Assert.NotNull(evidence);
    }

    /// <summary>Rejects invalid canonical management issuer origins.</summary>
    /// <param name="managementIssuer">The invalid management issuer.</param>
    [Theory]
    [InlineData("")]
    [InlineData("http://tenant.example.invalid/")]
    [InlineData("https://tenant.example.invalid")]
    [InlineData("https://tenant.example.invalid/api/v2/")]
    [InlineData("https://user@tenant.example.invalid/")]
    [InlineData("https://tenant.example.invalid/?query=1")]
    public void SettingsRejectInvalidManagementIssuer(string managementIssuer)
    {
        var error = Assert.Throws<ArgumentException>(() =>
            new Auth0Settings("https://identity.example.invalid/", "client", "secret", managementIssuer));
        Assert.Equal("managementIssuer", error.ParamName);
    }

    /// <summary>Checks implementation records remain private nested types.</summary>
    [Fact]
    public void ExtractedImplementationRecordsRemainPrivateNestedTypes()
    {
        foreach (var (parent, name) in new[]
        {
            (typeof(Auth0IdentityProvider), "UserResponse"),
            (typeof(Auth0ManagementTokenProvider), "CachedToken"),
            (typeof(Auth0ManagementTokenProvider), "TokenResponse"),
            (typeof(Auth0ProviderLogSource), "LogEntry")
        })
        {
            var type = parent.GetNestedType(name, BindingFlags.NonPublic);
            Assert.NotNull(type);
            Assert.True(type.IsNestedPrivate);
        }
    }
}
