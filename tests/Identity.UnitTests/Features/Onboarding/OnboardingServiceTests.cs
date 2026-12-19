using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Xunit;

namespace Identity.UnitTests.Features.Onboarding;

/// <summary>Verifies onboarding identity validation and store inputs.</summary>
public sealed class OnboardingServiceTests
{
    private static readonly IdentityProfile Profile = new("https://issuer.example.invalid/", "subject", "user@example.invalid", true, "Test User");

    /// <summary>Checks unverified or mismatched identities are rejected before store access.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task UnverifiedEmailAndMismatchedIdentityNeverReachTheStore()
    {
        var store = new RecordingStore();
        var unverified = new OnboardingService(new Provider(Profile with { EmailVerified = false }), store);
        await Assert.ThrowsAsync<IdentityNotVerifiedException>(() => unverified.CreateOrganizationAsync(Profile.Issuer, Profile.Subject, "Acme", "key", "correlation"));
        var mismatched = new OnboardingService(new Provider(Profile with { Subject = "other" }), store);
        await Assert.ThrowsAsync<InvalidOperationException>(() => mismatched.CreateOrganizationAsync(Profile.Issuer, Profile.Subject, "Acme", "key", "correlation"));
        Assert.Equal(0, store.Calls);
    }

    /// <summary>Checks invalid request inputs and malformed verified profiles are rejected.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task InvalidInputAndMalformedVerifiedProfileAreRejected()
    {
        var store = new RecordingStore();
        var service = new OnboardingService(new Provider(Profile), store);
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateOrganizationAsync("http://issuer.example.invalid/", Profile.Subject, "Acme", "key", "correlation"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateOrganizationAsync(Profile.Issuer, Profile.Subject, "  ", "key", "correlation"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateOrganizationAsync(Profile.Issuer, Profile.Subject, "Acme", "bad key", "correlation"));
        var invalidProfile = new OnboardingService(new Provider(Profile with { Email = "not an email" }), store);
        await Assert.ThrowsAsync<InvalidOperationException>(() => invalidProfile.CreateOrganizationAsync(Profile.Issuer, Profile.Subject, "Acme", "key", "correlation"));
        Assert.Equal(0, store.Calls);
    }

    /// <summary>Checks a valid onboarding request passes a trimmed organization name to the store.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ValidRequestPassesTrimmedNameToStore()
    {
        var store = new RecordingStore();
        var service = new OnboardingService(new Provider(Profile), store);
        var result = await service.CreateOrganizationAsync(Profile.Issuer, Profile.Subject, " Acme ", "key", "correlation");

        Assert.Equal("Acme", store.OrganizationName);
        Assert.Equal(1, store.Calls);
        Assert.Equal(store.Response, result);
    }

    /// <summary>Requires an invitation before an enterprise identity can create an application user.</summary>
    /// <param name="connection">The identity provider connection.</param>
    /// <param name="allowed">Whether the connection may onboard without an invitation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("customer-connection", false)]
    [InlineData(null, false)]
    [InlineData("database", true)]
    public async Task EnterpriseOnboardingCannotClaimUninvitedEmails(string? connection, bool allowed)
    {
        var store = new RecordingStore();
        var service = new OnboardingService(new Provider(Profile with { Connection = connection }), store,
            new OnboardingConnectionPolicy("database"));
        if (allowed)
            await service.CreateOrganizationAsync(Profile.Issuer, Profile.Subject, "Acme", "key", "correlation");
        else
            await Assert.ThrowsAsync<InvitationRequiredException>(() =>
                service.CreateOrganizationAsync(Profile.Issuer, Profile.Subject, "Acme", "key", "correlation"));
        Assert.Equal(allowed ? 1 : 0, store.Calls);
    }

    private sealed class Provider(IdentityProfile profile) : IIdentityProvider
    {
        /// <inheritdoc />
        public Task<IdentityProfile> GetProfileAsync(string issuer, string subject, CancellationToken cancellationToken) => Task.FromResult(profile);
    }

    private sealed class RecordingStore : IOnboardingStore
    {
        /// <summary>Gets the number of creation requests.</summary>
        public int Calls { get; private set; }
        /// <summary>Gets the recorded organization name.</summary>
        public string? OrganizationName { get; private set; }
        /// <summary>Gets the result returned by creation.</summary>
        public OnboardingResult Response { get; } = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        /// <inheritdoc />
        public Task<OnboardingResult> CreateAsync(IdentityProfile profile, string organizationName, string idempotencyKey, string correlationId, CancellationToken cancellationToken, string? description = null)
        {
            Calls++;
            OrganizationName = organizationName;
            return Task.FromResult(Response);
        }
    }
}
