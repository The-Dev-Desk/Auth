using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Create;
using Identity.Application.Features.Invitations.Delivery;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Application.Features.Onboarding;
using Identity.Application.Identity;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Invitations;
using Identity.Infrastructure.Persistence.Invitations.Create;
using Identity.Infrastructure.Persistence.Invitations.Delivery;
using Identity.Infrastructure.Persistence.Onboarding;
using Identity.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Features.Invitations;

/// <summary>Verifies SQL-backed invitation delivery leases and processing.</summary>
/// <param name="fixture">The migrated disposable database fixture.</param>
public sealed class InvitationDeliveryStoreTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    /// <summary>Verifies lease fencing, bounded retries, completion, and expired-secret cleanup.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DeliveryClaimsFenceRetriesCompletionAndExpiry()
    {
        var profile = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        Guid organizationId;
        await using (var db = Context())
            organizationId = (await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "Test", "setup", "test", CancellationToken.None)).OrganizationId;
        var keys = new TestKeyProvider();
        async Task<Guid> Create(string email, string idempotencyKey)
        {
            await using var db = Context();
            var service = new CreateInvitationService(new InvitationCreationStore(db, new InvitationSecretProtector(keys), TimeProvider.System), TimeProvider.System);
            var result = await service.CreateAsync(new(profile.Issuer, profile.Subject, organizationId, email, RoleCodes.Member,
                DateTimeOffset.UtcNow.AddDays(1), idempotencyKey, "test"));
            return result.Invitation!.Id;
        }
        async Task<IReadOnlyList<LeasedInvitationDelivery>> Claim(string worker)
        {
            await using var db = Context();
            return await new InvitationDeliveryStore(db).ClaimAsync(worker, 1, 2, TimeSpan.FromSeconds(30), CancellationToken.None);
        }
        var firstInvitation = await Create("one@example.invalid", "one");
        var first = Assert.Single(await Claim("first"));
        Assert.Equal(firstInvitation, first.InvitationId);
        Assert.Equal(1, first.Attempts);
        Assert.Empty(await Claim("other"));
        await using (var db = Context())
        {
            var store = new InvitationDeliveryStore(db);
            var content = await store.ReadAsync(first, CancellationToken.None);
            Assert.NotNull(content);
            Assert.Equal("one@example.invalid", content.RecipientEmail);
            Assert.Equal("Test", content.OrganizationName);
            var stale = new LeasedInvitationDelivery(first.MessageId, first.OrganizationId, first.InvitationId, "other:lease", first.Attempts);
            Assert.Null(await store.ReadAsync(stale, CancellationToken.None));
            Assert.False(await store.CompleteAsync(stale, CancellationToken.None));
            Assert.Equal(InvitationDeliveryRetryResult.LeaseLost, await store.RetryAsync(stale, 2, TimeSpan.Zero, false, "temporary", CancellationToken.None));
            Assert.Equal(InvitationDeliveryRetryResult.Scheduled, await store.RetryAsync(first, 2, TimeSpan.Zero, false, "temporary", CancellationToken.None));
        }
        var retry = Assert.Single(await Claim("second"));
        Assert.Equal(2, retry.Attempts);
        await using (var db = Context())
        {
            var store = new InvitationDeliveryStore(db);
            Assert.False(await store.CompleteAsync(first, CancellationToken.None));
            Assert.Equal(InvitationDeliveryRetryResult.DeadLettered, await store.RetryAsync(retry, 2, TimeSpan.Zero, false, "temporary", CancellationToken.None));
            Assert.Equal("failed", (await db.OutboxSecrets.SingleAsync(x => x.InvitationId == firstInvitation)).DeliveryStatus);
        }
        var secondId = await Create("two@example.invalid", "two");
        var thirdId = await Create("three@example.invalid", "three");
        var concurrent = await Task.WhenAll(Claim("worker-a"), Claim("worker-b"));
        var leases = concurrent.SelectMany(x => x).ToList();
        while (leases.Count < 2)
        {
            var followup = await Claim("worker-followup");
            Assert.NotEmpty(followup);
            leases.AddRange(followup);
        }
        Assert.Equal(2, leases.Count);
        Assert.Equal(new[] { secondId, thirdId }.Order(), leases.Select(x => x.InvitationId).Order());
        await using (var db = Context())
        {
            var store = new InvitationDeliveryStore(db);
            Assert.True(await store.CompleteAsync(leases[0], CancellationToken.None));
            Assert.False(await store.CompleteAsync(leases[0], CancellationToken.None));
            Assert.False(await db.OutboxSecrets.AnyAsync(x => x.MessageId == leases[0].MessageId));
            await db.OutboxSecrets.Where(x => x.MessageId == leases[1].MessageId).ExecuteUpdateAsync(set => set
                .SetProperty(x => x.DeliveryLeaseUntil, DateTimeOffset.UtcNow.AddSeconds(-1)));
        }
        var recovered = Assert.Single(await Claim("recovery"));
        Assert.Equal(leases[1].MessageId, recovered.MessageId);
        Assert.NotEqual(leases[1].LeaseOwner, recovered.LeaseOwner);
        await using (var db = Context())
        {
            var store = new InvitationDeliveryStore(db);
            Assert.False(await store.CompleteAsync(leases[1], CancellationToken.None));
            await db.OutboxSecrets.Where(x => x.MessageId == recovered.MessageId).ExecuteUpdateAsync(set => set
                .SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1))
                .SetProperty(x => x.DeliveryLeaseUntil, DateTimeOffset.UtcNow.AddSeconds(-1)));
            Assert.Equal(1, await store.DeleteExpiredSecretsAsync(100, CancellationToken.None));
            Assert.False(await db.OutboxSecrets.AnyAsync(x => x.MessageId == recovered.MessageId));
        }
    }

    /// <summary>Verifies delivery sends a valid acceptance token and removes its retained encrypted secret.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ProcessorDeliversDecryptableInvitationAndDeletesOnlyDeliverySecret()
    {
        var profile = new IdentityProfile("https://issuer.example.invalid/", Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}@example.invalid", true, "Owner");
        var keys = new TestKeyProvider();
        await using var db = Context();
        var owner = await new OnboardingStore(db, TimeProvider.System).CreateAsync(profile, "R&D <Partners>", Guid.NewGuid().ToString("N"), "test", CancellationToken.None);
        var created = await new CreateInvitationService(new InvitationCreationStore(db, new InvitationSecretProtector(keys), TimeProvider.System), TimeProvider.System)
            .CreateAsync(new(profile.Issuer, profile.Subject, owner.OrganizationId, "recipient@example.invalid", RoleCodes.Member,
                DateTimeOffset.UtcNow.AddDays(1), "deliver", "test"));
        var store = new InvitationDeliveryStore(db);
        var lease = Assert.Single(await store.ClaimAsync("test-worker", 1, 3, TimeSpan.FromMinutes(2), CancellationToken.None));
        Assert.Equal(created.Invitation!.Id, lease.InvitationId);
        var email = new RecordingEmail();
        var processor = new InvitationDeliveryProcessor(store, new InvitationSecretProtector(keys), email, new Uri("https://app.example.invalid/accept"), 3);
        Assert.Equal(InvitationDeliveryOutcome.Sent, await processor.ProcessAsync(lease, CancellationToken.None));
        Assert.Equal("recipient@example.invalid", email.Recipient);
        Assert.Equal("R&D <Partners>", email.OrganizationName);
        Assert.True(InvitationToken.TryDecode(email.Link!.Fragment[1..], out var id, out var token));
        Assert.Equal(lease.InvitationId, id);
        Assert.Equal((await db.Invitations.SingleAsync(x => x.Id == id)).TokenHash, SHA256.HashData(token!));
        CryptographicOperations.ZeroMemory(token!);
        Assert.False(await db.OutboxSecrets.AnyAsync(x => x.MessageId == lease.MessageId));
    }

    private IdentityDbContext Context() => fixture.CreateContext();

    private sealed class TestKeyProvider : IInvitationEncryptionKeyProvider
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        /// <inheritdoc />
        public Task<InvitationEncryptionKey> GetOwnedActiveKeyAsync(CancellationToken cancellationToken) => Task.FromResult(new InvitationEncryptionKey("v1", (byte[])key.Clone()));
        /// <inheritdoc />
        public Task<byte[]> GetOwnedKeyAsync(string version, CancellationToken cancellationToken) => Task.FromResult((byte[])key.Clone());
    }

    private sealed class RecordingEmail : IInvitationEmailProvider
    {
        /// <summary>Gets the recipient captured by the most recent send.</summary>
        public string? Recipient { get; private set; }
        /// <summary>Gets the inviting organization captured by the most recent send.</summary>
        public string? OrganizationName { get; private set; }
        /// <summary>Gets the acceptance link captured by the most recent send.</summary>
        public Uri? Link { get; private set; }
        /// <inheritdoc />
        public Task SendAsync(string recipientEmail, string organizationName, Uri invitationLink, CancellationToken cancellationToken)
        {
            Recipient = recipientEmail;
            OrganizationName = organizationName;
            Link = invitationLink;
            return Task.CompletedTask;
        }
    }
}
