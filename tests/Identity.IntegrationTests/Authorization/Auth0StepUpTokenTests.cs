using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Identity.Auth0;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Identity.IntegrationTests.Authorization;

/// <summary>Verifies step-up evidence against validated Auth0 bearer tokens.</summary>
public sealed class Auth0StepUpTokenTests
{
    /// <summary>Checks signatures, audience, and unique MFA claims before accepting step-up evidence.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task EvidenceRequiresAValidatedSignedBearerWithTheExpectedAudienceAndUniqueClaims()
    {
        const string issuer = "https://identity.example.invalid/";
        const string audience = "https://api.example.invalid/";
        const string claimNamespace = "https://claims.example.invalid/auth/";
        var now = DateTimeOffset.UtcNow;
        var at = now.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        using var key = RSA.Create(2048);
        using var wrongKey = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key);
        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = issuer,
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.Zero
        };
        var verifier = new Auth0StepUpEvidence(issuer, claimNamespace, ["admin-client"], TimeProvider.System);
        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var claims = new[] { new Claim("sub", "auth0|human"), new Claim("azp", "admin-client"),
            new Claim(claimNamespace + "mfa_at", at), new Claim(claimNamespace + "mfa_factor", "otp") };
        string Token(RSA rsa, string tokenAudience, IEnumerable<Claim> tokenClaims) => new JwtSecurityTokenHandler().WriteToken(
            new JwtSecurityToken(issuer, tokenAudience, tokenClaims, now.AddMinutes(-1).UtcDateTime, now.AddMinutes(1).UtcDateTime,
                new SigningCredentials(new RsaSecurityKey(rsa), SecurityAlgorithms.RsaSha256)));

        var valid = await handler.ValidateTokenAsync(Token(key, audience, claims), parameters);
        Assert.True(valid.IsValid);
        Assert.True(verifier.HasRecentStrongAuthentication(new ClaimsPrincipal(valid.ClaimsIdentity)));
        var duplicate = await handler.ValidateTokenAsync(Token(key, audience, claims.Append(new Claim(claimNamespace + "mfa_factor", "otp"))), parameters);
        Assert.True(duplicate.IsValid);
        Assert.False(verifier.HasRecentStrongAuthentication(new ClaimsPrincipal(duplicate.ClaimsIdentity)));
        Assert.False((await handler.ValidateTokenAsync(Token(wrongKey, audience, claims), parameters)).IsValid);
        Assert.False((await handler.ValidateTokenAsync(Token(key, "https://other.invalid/", claims), parameters)).IsValid);
    }
}
