using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Delivery;
using Identity.Application.Features.Invitations.Secrets;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies invitation delivery, lease fencing, and retry behavior.</summary>
public sealed class InvitationDeliveryProcessorTests
{
    private static readonly Uri BaseUri = new("https://app.example.invalid/accept");
    private static LeasedInvitationDelivery Lease() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "worker:lease", 1);

    /// <summary>Checks token delivery in the URI fragment and plaintext clearing after completion.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SendsTokenInFragmentAndClearsPlaintextAfterFencedCompletion()
    {
        var lease = Lease();
        var store = new Store();
        var protector = new Protector();
        var email = new Email();
        var result = await new InvitationDeliveryProcessor(store, protector, email, BaseUri, 3).ProcessAsync(lease, CancellationToken.None);
        Assert.Equal(InvitationDeliveryOutcome.Sent, result);
        Assert.Equal("person@example.invalid", email.Recipient);
        Assert.Equal("Renamed organization", email.OrganizationName);
        Assert.Equal("https://app.example.invalid/accept", email.Link!.GetLeftPart(UriPartial.Path));
        Assert.Empty(email.Link.Query);
        Assert.True(InvitationToken.TryDecode(email.Link.Fragment[1..], out var id, out var decoded));
        Assert.Equal(lease.InvitationId, id);
        Assert.Equal(Enumerable.Repeat((byte)42, 32), decoded);
        Assert.All(protector.Token, value => Assert.Equal(0, value));
        Assert.Equal(2, store.Reads);
        Assert.Equal(1, store.Completions);
    }

    /// <summary>Checks losing the lease before sending prevents email and clears plaintext.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RevocationOrLostLeaseBeforeSendPreventsEmailAndClearsToken()
    {
        var store = new Store { LoseOnSecondRead = true };
        var protector = new Protector();
        var email = new Email();
        var result = await new InvitationDeliveryProcessor(store, protector, email, BaseUri, 3).ProcessAsync(Lease(), CancellationToken.None);
        Assert.Equal(InvitationDeliveryOutcome.LeaseLost, result);
        Assert.Null(email.Link);
        Assert.Equal(0, store.Completions);
        Assert.All(protector.Token, value => Assert.Equal(0, value));
    }

    /// <summary>Checks email failures are classified without persisting sensitive details.</summary>
    /// <param name="retryable">Whether the email error is retryable.</param>
    /// <param name="expected">The expected processing outcome.</param>
    /// <param name="permanent">Whether the stored failure is permanent.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(true, InvitationDeliveryOutcome.RetryScheduled, false)]
    [InlineData(false, InvitationDeliveryOutcome.DeadLettered, true)]
    public async Task ClassifiesEmailFailuresAndDoesNotPersistSensitiveError(bool retryable, InvitationDeliveryOutcome expected, bool permanent)
    {
        var store = new Store();
        var protector = new Protector();
        var email = new Email { Failure = new InvitationEmailException("sensitive response", retryable) };
        var result = await new InvitationDeliveryProcessor(store, protector, email, BaseUri, 3).ProcessAsync(Lease(), CancellationToken.None);
        Assert.Equal(expected, result);
        Assert.Equal(permanent, store.Permanent);
        Assert.Equal("email_failure", store.FailureCode);
        Assert.InRange(store.Delay, TimeSpan.FromSeconds(24), TimeSpan.FromSeconds(36));
        Assert.All(protector.Token, value => Assert.Equal(0, value));
    }

    /// <summary>Checks unavailable keys are retried and invalid secrets are dead-lettered.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task KeyAndAuthenticationFailuresHaveExplicitRetryBehavior()
    {
        var store = new Store();
        var protector = new Protector { Failure = new InvitationEncryptionKeyUnavailableException("unavailable") };
        var processor = new InvitationDeliveryProcessor(store, protector, new Email(), BaseUri, 3);
        Assert.Equal(InvitationDeliveryOutcome.RetryScheduled, await processor.ProcessAsync(Lease(), CancellationToken.None));
        Assert.Equal("key_unavailable", store.FailureCode);
        protector.Failure = new CryptographicException("private");
        Assert.Equal(InvitationDeliveryOutcome.DeadLettered, await processor.ProcessAsync(Lease(), CancellationToken.None));
        Assert.True(store.Permanent);
        Assert.Equal("secret_invalid", store.FailureCode);
    }

    /// <summary>Checks lost completion fences and validation of unsafe delivery base URLs.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReportsLostFenceAfterSendAndRejectsUnsafeBaseUrls()
    {
        var store = new Store { Complete = false };
        var protector = new Protector();
        var email = new Email();
        Assert.Equal(InvitationDeliveryOutcome.LeaseLostAfterSend,
            await new InvitationDeliveryProcessor(store, protector, email, BaseUri, 3).ProcessAsync(Lease(), CancellationToken.None));
        Assert.NotNull(email.Link);
        Assert.All(protector.Token, value => Assert.Equal(0, value));
        Assert.Throws<ArgumentException>(() => new InvitationDeliveryProcessor(store, protector, email, new Uri("http://app.example.invalid/"), 3));
        Assert.Throws<ArgumentException>(() => new InvitationDeliveryProcessor(store, protector, email, new Uri("https://app.example.invalid/?token=x"), 3));
        Assert.Throws<ArgumentException>(() => new InvitationDeliveryProcessor(store, protector, email, new Uri("https://app.example.invalid/#x"), 3));
    }

    private sealed class Store : IInvitationDeliveryStore
    {
        /// <summary>Gets the number of delivery reads.</summary>
        public int Reads { get; private set; }
        /// <summary>Gets the number of completion attempts.</summary>
        public int Completions { get; private set; }
        /// <summary>Gets whether the second read simulates a lost lease.</summary>
        public bool LoseOnSecondRead { get; init; }
        /// <summary>Gets the completion result to return.</summary>
        public bool Complete { get; init; } = true;
        /// <summary>Gets whether the last retry was permanent.</summary>
        public bool Permanent { get; private set; }
        /// <summary>Gets the last recorded failure code.</summary>
        public string? FailureCode { get; private set; }
        /// <summary>Gets the last recorded retry delay.</summary>
        public TimeSpan Delay { get; private set; }
        /// <inheritdoc />
        public Task<IReadOnlyList<LeasedInvitationDelivery>> ClaimAsync(
            string workerId, int maximumCount, int maxAttempts, TimeSpan leaseDuration, CancellationToken cancellationToken) => throw new NotSupportedException();
        /// <inheritdoc />
        public Task<InvitationDeliveryContent?> ReadAsync(LeasedInvitationDelivery lease, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult<InvitationDeliveryContent?>(LoseOnSecondRead && Reads == 2 ? null :
                new InvitationDeliveryContent("person@example.invalid", Reads == 1 ? "Original organization" : "Renamed organization",
                    new ProtectedInvitationSecret("v1", new byte[12], new byte[32], new byte[16])));
        }

        /// <inheritdoc />
        public Task<bool> CompleteAsync(LeasedInvitationDelivery lease, CancellationToken cancellationToken) { Completions++; return Task.FromResult(Complete); }
        /// <inheritdoc />
        public Task<InvitationDeliveryRetryResult> RetryAsync(
            LeasedInvitationDelivery lease, int maxAttempts, TimeSpan delay, bool permanent, string failureCode, CancellationToken cancellationToken)
        {
            Permanent = permanent; FailureCode = failureCode; Delay = delay;
            return Task.FromResult(permanent ? InvitationDeliveryRetryResult.DeadLettered : InvitationDeliveryRetryResult.Scheduled);
        }

        /// <inheritdoc />
        public Task<int> DeleteExpiredSecretsAsync(int maximumCount, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Protector : IInvitationSecretProtector
    {
        /// <summary>Gets the plaintext token returned by the fake.</summary>
        public byte[] Token { get; } = [.. Enumerable.Repeat((byte)42, 32)];
        /// <summary>Gets or sets the exception thrown during decryption.</summary>
        public Exception? Failure { get; set; }
        /// <inheritdoc />
        public Task<ProtectedInvitationSecret> ProtectAsync(
            Guid organizationId, Guid invitationId, Guid messageId, ReadOnlyMemory<byte> token, CancellationToken cancellationToken) => throw new NotSupportedException();
        /// <inheritdoc />
        public Task<byte[]> UnprotectAsync(Guid organizationId, Guid invitationId, Guid messageId, ProtectedInvitationSecret secret, CancellationToken cancellationToken)
        {
            if (Failure is not null) throw Failure;

            return Task.FromResult(Token);
        }
    }

    private sealed class Email : IInvitationEmailProvider
    {
        /// <summary>Gets the recorded recipient.</summary>
        public string? Recipient { get; private set; }
        /// <summary>Gets the recorded organization name.</summary>
        public string? OrganizationName { get; private set; }
        /// <summary>Gets the recorded invitation link.</summary>
        public Uri? Link { get; private set; }
        /// <summary>Gets the configured send failure.</summary>
        public InvitationEmailException? Failure { get; init; }
        /// <inheritdoc />
        public Task SendAsync(string recipientEmail, string organizationName, Uri invitationLink, CancellationToken cancellationToken)
        {
            Recipient = recipientEmail; OrganizationName = organizationName; Link = invitationLink;
            if (Failure is not null) throw Failure;

            return Task.CompletedTask;
        }
    }
}
