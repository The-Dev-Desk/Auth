using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Accept;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies invitation token validation and acceptance decisions.</summary>
public sealed class InvitationAcceptanceTests
{
    private static readonly IdentityProfile Profile = new("https://issuer.example.invalid/", "subject", "user@example.invalid", true, "Test User");

    /// <summary>Checks token encoding round-trips and rejects malformed or noncanonical forms.</summary>
    [Fact]
    public void TokenEncodingRoundTripsAndRejectsNonCanonicalForms()
    {
        var invitationId = Guid.Parse("12345678-9abc-4def-8123-456789abcdef");
        var bytes = new byte[32];
        var token = InvitationToken.Encode(invitationId, bytes);
        Assert.Equal("123456789abc4def8123456789abcdef." + new string('A', 43), token);
        Assert.True(InvitationToken.TryDecode(token, out var decodedId, out var decoded));
        Assert.Equal(invitationId, decodedId);
        Assert.Equal(bytes, decoded);
        foreach (var invalid in new string?[] { null, "", token + "=", token.ToUpperInvariant(), token[..^1] + "B", token[..^1] + "+", Guid.Empty.ToString("N") + token[32..] })
        {
            Assert.False(InvitationToken.TryDecode(invalid, out var rejectedId, out var rejected));
            Assert.Equal(Guid.Empty, rejectedId);
            Assert.Null(rejected);
        }
        Assert.Throws<ArgumentException>(() => InvitationToken.Encode(Guid.Empty, bytes));
        Assert.Throws<ArgumentException>(() => InvitationToken.Encode(invitationId, new byte[31]));
    }

    /// <summary>Checks invalid tokens and invalid identity profiles are rejected before store access.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task InvalidTokensAndUnverifiedOrMismatchedProfilesNeverReachTheStore()
    {
        var store = new RecordingStore();
        var provider = new Provider(Profile);
        var service = new AcceptInvitationService(provider, store, TimeProvider.System);
        Assert.Equal(InvitationAcceptanceStatus.InvalidOrExpired, (await service.AcceptAsync(Profile.Issuer, Profile.Subject, "invalid", "test", false)).Status);
        Assert.Equal(0, provider.Calls);
        var token = InvitationToken.Encode(Guid.NewGuid(), new byte[32]);
        await Assert.ThrowsAsync<IdentityNotVerifiedException>(() => new AcceptInvitationService(new Provider(Profile with { EmailVerified = false }), store, TimeProvider.System)
            .AcceptAsync(Profile.Issuer, Profile.Subject, token, "test", false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new AcceptInvitationService(new Provider(Profile with { Subject = "other" }), store, TimeProvider.System)
            .AcceptAsync(Profile.Issuer, Profile.Subject, token, "test", false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new AcceptInvitationService(new Provider(Profile with { Email = "invalid" }), store, TimeProvider.System)
            .AcceptAsync(Profile.Issuer, Profile.Subject, token, "test", false));
        Assert.Equal(0, store.Calls);
    }

    /// <summary>Checks a token matching the stored hash completes acceptance.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ValidTokenIsComparedWithTheStoredHashBeforeAcceptance()
    {
        var store = new RecordingStore();
        var id = Guid.NewGuid();
        var bytes = RandomNumberGenerator.GetBytes(32);
        store.StoredHash = SHA256.HashData(bytes);
        var result = await new AcceptInvitationService(new Provider(Profile), store, TimeProvider.System)
            .AcceptAsync(Profile.Issuer, Profile.Subject, InvitationToken.Encode(id, bytes), "test", true);
        Assert.Equal(InvitationAcceptanceStatus.Accepted, result.Status);
        Assert.Equal(id, store.InvitationId);
        Assert.True(store.Completed);
        Assert.Equal(1, store.Calls);
    }

    /// <summary>Rejects an enterprise identity from a different organization before changing membership.</summary>
    /// <param name="connection">The identity provider connection.</param>
    /// <param name="mapped">The invitation organization's bound connection, if any.</param>
    /// <param name="domainAllowed">Whether the email domain is allowed for the connection.</param>
    /// <param name="allowed">Whether invitation acceptance should succeed.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("customer-a", "customer-a", true, true)]
    [InlineData("customer-a", "customer-a", false, false)]
    [InlineData("customer-a", "customer-b", true, false)]
    [InlineData("customer-a", null, true, false)]
    [InlineData("database", null, false, true)]
    [InlineData(null, "customer-a", true, false)]
    public async Task AcceptanceRequiresTheInvitationOrganizationsConnection(string? connection, string? mapped, bool domainAllowed, bool allowed)
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var store = new RecordingStore { StoredHash = SHA256.HashData(bytes) };
        var lookup = new ConnectionLookup(mapped);
        var policy = new InvitationConnectionPolicy(lookup, new Domains(domainAllowed), "database");
        var service = new AcceptInvitationService(new Provider(Profile with { Connection = connection }), store, TimeProvider.System, policy);

        var result = await service.AcceptAsync(Profile.Issuer, Profile.Subject,
            InvitationToken.Encode(Guid.NewGuid(), bytes), "test", true);

        Assert.Equal(allowed ? InvitationAcceptanceStatus.Accepted : InvitationAcceptanceStatus.InvalidOrExpired, result.Status);
        Assert.Equal(allowed, store.Completed);
        if (!allowed) Assert.Equal(0, store.IdentityReads);
    }

    /// <summary>Checks acceptance outcomes and disposal across locked invitation and identity states.</summary>
    /// <param name="scenario">The fake invitation or identity state to exercise.</param>
    /// <param name="expected">The expected acceptance status.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("wrong-hash", InvitationAcceptanceStatus.InvalidOrExpired)]
    [InlineData("wrong-email", InvitationAcceptanceStatus.InvalidOrExpired)]
    [InlineData("inactive-organization", InvitationAcceptanceStatus.InvalidOrExpired)]
    [InlineData("invalid-identity", InvitationAcceptanceStatus.InvalidOrExpired)]
    [InlineData("expired", InvitationAcceptanceStatus.InvalidOrExpired)]
    [InlineData("revoked", InvitationAcceptanceStatus.InvalidOrExpired)]
    [InlineData("mfa", InvitationAcceptanceStatus.MfaRequired)]
    [InlineData("member", InvitationAcceptanceStatus.AlreadyMember)]
    [InlineData("replay", InvitationAcceptanceStatus.Replayed)]
    [InlineData("inactive-replay", InvitationAcceptanceStatus.InvalidOrExpired)]
    public async Task DecisionsUseLockedInvitationAndIdentityState(string scenario, InvitationAcceptanceStatus expected)
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var store = new RecordingStore { StoredHash = SHA256.HashData(bytes), Scenario = scenario };
        if (scenario == "wrong-hash") store.StoredHash = new byte[32];
        var result = await new AcceptInvitationService(new Provider(Profile), store, TimeProvider.System)
            .AcceptAsync(Profile.Issuer, Profile.Subject, InvitationToken.Encode(Guid.NewGuid(), bytes), "test", false);
        Assert.Equal(expected, result.Status);
        Assert.False(store.Completed);
        Assert.True(store.Disposed);
        if (scenario is "wrong-hash" or "wrong-email" or "inactive-organization") Assert.Equal(0, store.IdentityReads);
    }

    private sealed class Provider(IdentityProfile profile) : IIdentityProvider
    {
        /// <summary>Gets the number of profile requests.</summary>
        public int Calls { get; private set; }
        /// <inheritdoc />
        public Task<IdentityProfile> GetProfileAsync(string issuer, string subject, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(profile);
        }
    }

    private sealed class ConnectionLookup(string? connection) : IInvitationConnectionLookup
    {
        /// <inheritdoc />
        public Task<InvitationConnection?> FindAsync(Guid organizationId, CancellationToken cancellationToken) =>
            Task.FromResult(connection is null ? null : new InvitationConnection("con_customer", connection));
    }

    private sealed class Domains(bool allowed) : IEnterpriseConnectionDomains
    {
        /// <inheritdoc />
        public Task<bool> IsEmailDomainAllowedAsync(InvitationConnection connection, string email, CancellationToken cancellationToken) =>
            Task.FromResult(allowed);
    }

    private sealed class RecordingStore : IInvitationAcceptanceStore, IInvitationAcceptanceTransaction
    {
        /// <summary>Gets the number of transaction requests.</summary>
        public int Calls { get; private set; }
        /// <summary>Gets the invitation identifier from the transaction request.</summary>
        public Guid InvitationId { get; private set; }
        /// <summary>Gets or sets the token hash returned by the fake.</summary>
        public byte[] StoredHash { get; set; } = new byte[32];
        /// <summary>Gets or sets the state scenario returned by the fake.</summary>
        public string Scenario { get; set; } = "success";
        /// <summary>Gets whether completion was called.</summary>
        public bool Completed { get; private set; }
        /// <summary>Gets whether the transaction was disposed.</summary>
        public bool Disposed { get; private set; }
        /// <summary>Gets the number of identity reads.</summary>
        public int IdentityReads { get; private set; }
        private readonly Guid existingUserId = Guid.NewGuid();
        /// <inheritdoc />
        public Task<IInvitationAcceptanceTransaction> BeginAsync(IdentityProfile profile, Guid invitationId,
            string correlationId, CancellationToken cancellationToken)
        {
            Calls++;
            InvitationId = invitationId;
            return Task.FromResult<IInvitationAcceptanceTransaction>(this);
        }

        /// <inheritdoc />
        public Task<InvitationAcceptanceState?> ReadInvitationAsync(CancellationToken cancellationToken) =>
            Task.FromResult<InvitationAcceptanceState?>(new(InvitationId, Guid.NewGuid(), StoredHash,
                Scenario == "wrong-email" ? "OTHER@EXAMPLE.INVALID" : Profile.Email.ToUpperInvariant(),
                Scenario is "replay" or "inactive-replay" ? "accepted" : Scenario == "revoked" ? "revoked" : "pending",
                Scenario is "mfa" or "success" ? RoleCodes.Admin : RoleCodes.Member,
                Scenario == "expired" ? DateTimeOffset.UtcNow.AddMinutes(-1) : DateTimeOffset.UtcNow.AddDays(1),
                Scenario is "replay" or "inactive-replay" ? existingUserId : null, 0, Scenario != "inactive-organization"));
        /// <inheritdoc />
        public Task<InvitationAcceptanceIdentity> ReadIdentityAsync(Guid organizationId, CancellationToken cancellationToken)
        {
            IdentityReads++;
            return Task.FromResult(new InvitationAcceptanceIdentity(
                Scenario is "member" or "replay" or "inactive-replay" ? existingUserId : null, Scenario != "invalid-identity"));
        }

        /// <inheritdoc />
        public Task<bool> HasMembershipAsync(Guid organizationId, Guid userId, bool activeOnly, CancellationToken cancellationToken) =>
            Task.FromResult(Scenario is "member" or "replay");
        /// <inheritdoc />
        public Task<InvitationAcceptanceResult> CompleteAsync(InvitationAcceptanceState invitation, Guid? userId, CancellationToken cancellationToken)
        {
            Completed = true;
            return Task.FromResult(new InvitationAcceptanceResult(InvitationAcceptanceStatus.Accepted));
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
