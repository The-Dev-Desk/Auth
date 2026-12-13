using System.Globalization;
using System.Security.Claims;
using Identity.Auth0;
using Xunit;

namespace Identity.UnitTests.Auth0;

/// <summary>Verifies Auth0 MFA evidence, claim validation, and time windows.</summary>
public sealed class Auth0StepUpEvidenceTests
{
    private const string Issuer = "https://identity.example.invalid/";
    private const string Namespace = "https://claims.example.invalid/auth/";
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly Auth0StepUpEvidence Verifier = new(Issuer, Namespace, ["admin-client"], new FrozenTimeProvider(Now));

    /// <summary>Checks supported factors at and outside the five-minute boundary.</summary>
    /// <param name="factor">The supported MFA factor.</param>
    [Theory]
    [InlineData("otp")]
    [InlineData("webauthn-platform")]
    [InlineData("webauthn-roaming")]
    public void AcceptsSupportedFactorsAtTheExactFiveMinuteBoundary(string factor)
    {
        Assert.True(Verifier.HasRecentStrongAuthentication(Principal(Now.AddMinutes(-5), factor)));
        Assert.False(Verifier.HasRecentStrongAuthentication(Principal(Now.AddMinutes(-5).AddMilliseconds(-1), factor)));
        Assert.False(Verifier.HasRecentStrongAuthentication(Principal(Now.AddMilliseconds(1), factor)));
    }

    /// <summary>Checks unapproved MFA factors are rejected.</summary>
    /// <param name="factor">The unapproved MFA factor.</param>
    [Theory]
    [InlineData("phone")]
    [InlineData("email")]
    [InlineData("push-notification")]
    [InlineData("recovery-code")]
    [InlineData("")]
    public void RejectsUnapprovedFactors(string factor) => Assert.False(Verifier.HasRecentStrongAuthentication(Principal(Now, factor)));

    /// <summary>Checks missing, duplicate, malformed, and untrusted claims fail closed.</summary>
    [Fact]
    public void RejectsMissingDuplicateMalformedAndUntrustedIdentityClaims()
    {
        foreach (var type in new[] { "sub", "iss", "azp", Namespace + "mfa_at", Namespace + "mfa_factor" })
        {
            var missing = Principal(Now, "otp");
            var identity = (ClaimsIdentity)missing.Identity!;
            identity.RemoveClaim(identity.FindFirst(type)!);
            Assert.False(Verifier.HasRecentStrongAuthentication(missing));
            var duplicate = Principal(Now, "otp");
            ((ClaimsIdentity)duplicate.Identity!).AddClaim(new Claim(type, "duplicate"));
            Assert.False(Verifier.HasRecentStrongAuthentication(duplicate));
        }
        foreach (var (type, value) in new[] { ("iss", "https://other.example.invalid/"), ("azp", "other-client"),
                     ("sub", "client@clients"), (Namespace + "mfa_at", "not-a-date") })
        {
            var principal = Principal(Now, "otp");
            var identity = (ClaimsIdentity)principal.Identity!;
            identity.RemoveClaim(identity.FindFirst(type)!);
            identity.AddClaim(new Claim(type, value));
            Assert.False(Verifier.HasRecentStrongAuthentication(principal));
        }
        var delegated = Principal(Now, "otp");
        ((ClaimsIdentity)delegated.Identity!).AddClaim(new Claim("act", "{}"));
        Assert.False(Verifier.HasRecentStrongAuthentication(delegated));
        var multiple = Principal(Now, "otp");
        multiple.AddIdentity(new ClaimsIdentity());
        Assert.False(Verifier.HasRecentStrongAuthentication(multiple));
        Assert.False(Verifier.HasRecentStrongAuthentication(new ClaimsPrincipal(new ClaimsIdentity(Principal(Now, "otp").Claims))));
    }

    /// <summary>Allows only trusted human clients when MFA enforcement is optional.</summary>
    [Fact]
    public void AllowedHumanDoesNotRequireMfaButRejectsUntrustedCallers()
    {
        var human = Principal(Now, "otp");
        var identity = (ClaimsIdentity)human.Identity!;
        identity.RemoveClaim(identity.FindFirst(Namespace + "mfa_at")!);
        identity.RemoveClaim(identity.FindFirst(Namespace + "mfa_factor")!);
        Assert.True(Verifier.IsAllowedHuman(human));
        Assert.False(Verifier.HasRecentStrongAuthentication(human));

        foreach (var (type, value) in new[] { ("sub", "client@clients"), ("azp", "other-client"), ("iss", "https://other.example.invalid/") })
        {
            var principal = Principal(Now, "otp");
            var claims = (ClaimsIdentity)principal.Identity!;
            claims.RemoveClaim(claims.FindFirst(type)!);
            claims.AddClaim(new Claim(type, value));
            Assert.False(Verifier.IsAllowedHuman(principal));
        }

        identity.AddClaim(new Claim("act", "{}"));
        Assert.False(Verifier.IsAllowedHuman(human));
    }

    /// <summary>Checks unsafe issuers, namespaces, clients, and freshness windows are rejected.</summary>
    [Fact]
    public void RejectsUnsafeConfiguration()
    {
        Assert.Throws<ArgumentException>(() => new Auth0StepUpEvidence("http://identity.example.invalid/", Namespace, ["client"], TimeProvider.System));
        Assert.Throws<ArgumentException>(() => new Auth0StepUpEvidence(Issuer, "https://claims.example.invalid/path?query=1", ["client"], TimeProvider.System));
        Assert.Throws<ArgumentException>(() => new Auth0StepUpEvidence(Issuer, Namespace, [], TimeProvider.System));
        Assert.Throws<ArgumentException>(() => new Auth0StepUpEvidence(Issuer, Namespace, [" "], TimeProvider.System));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Auth0StepUpEvidence(Issuer, Namespace, ["client"], TimeProvider.System, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Auth0StepUpEvidence(Issuer, Namespace, ["client"], TimeProvider.System, TimeSpan.FromDays(2)));
    }

    /// <summary>Checks MFA evidence freshness at the configured twelve-hour boundary.</summary>
    [Fact]
    public void TenantMfaEvidenceAcceptsOnlyTheConfiguredTwelveHourWindow()
    {
        var verifier = new Auth0StepUpEvidence(Issuer, Namespace, ["admin-client"], new FrozenTimeProvider(Now), TimeSpan.FromHours(12));
        Assert.True(verifier.HasRecentStrongAuthentication(Principal(Now.AddHours(-12), "otp")));
        Assert.False(verifier.HasRecentStrongAuthentication(Principal(Now.AddHours(-12).AddMilliseconds(-1), "otp")));
        Assert.False(verifier.HasRecentStrongAuthentication(Principal(Now.AddMilliseconds(1), "otp")));
    }

    private static ClaimsPrincipal Principal(DateTimeOffset at, string factor) => new(new ClaimsIdentity([
        new Claim("sub", "auth0|human"), new Claim("iss", Issuer), new Claim("azp", "admin-client"),
        new Claim(Namespace + "mfa_at", at.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)),
        new Claim(Namespace + "mfa_factor", factor)
    ], "Bearer"));

    private sealed class FrozenTimeProvider(DateTimeOffset now) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => now;
    }

}
