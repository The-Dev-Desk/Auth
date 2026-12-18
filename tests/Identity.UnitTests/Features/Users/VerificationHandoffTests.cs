using System.Security.Cryptography;
using Identity.Application.Features.Invitations;
using Identity.Application.Features.Invitations.Prepare;
using Identity.Application.Features.Users.Verification;
using Identity.Application.Identity;
using Identity.Infrastructure.Security;
using Xunit;

namespace Identity.UnitTests.Features.Users;

/// <summary>Exercises verification handoff confidentiality and trusted provider checks.</summary>
public sealed class VerificationHandoffTests
{
    private const string Issuer = "https://issuer.example.invalid/";
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Checks handoffs are encrypted, authenticated, and use fresh nonces.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ProtectedHandoffRoundTripsAndRejectsTampering()
    {
        var keys = new Keys();
        var protector = new VerificationHandoffProtector(keys);
        var handoff = new VerificationHandoff(Issuer, "subject", "private@example.invalid",
            new Uri("https://issuer.example.invalid/verify?ticket=private"), "invitation-secret", Now.AddHours(1));
        var first = await protector.ProtectAsync(handoff, CancellationToken.None);
        var second = await protector.ProtectAsync(handoff, CancellationToken.None);
        Assert.NotEqual(first, second);
        Assert.DoesNotContain("private", first);
        Assert.DoesNotContain("invitation-secret", first);
        Assert.Equal(handoff, await protector.UnprotectAsync(first, CancellationToken.None));
        Assert.All(keys.LastKey!, value => Assert.Equal(0, value));
        var parts = first.Split('.');
        var changed = parts[2].ToCharArray();
        changed[10] = changed[10] == 'A' ? 'B' : 'A';
        Assert.Null(await protector.UnprotectAsync($"{parts[0]}.{parts[1]}.{new string(changed)}", CancellationToken.None));
        Assert.Null(await protector.UnprotectAsync("invalid", CancellationToken.None));
    }

    /// <summary>Checks that verification must be confirmed by the provider before identity or invitation is returned.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ResolvesOnlyTrustedVerifiedAccountAndInvitation()
    {
        var identity = new Identity();
        var invite = new Invitations();
        var protector = new VerificationHandoffProtector(new Keys());
        var delivery = new Delivery();
        var service = Service(identity, protector, delivery, invite);
        Assert.True(await service.SendAsync(Issuer, "subject", invite.Token, CancellationToken.None));
        Assert.NotNull(delivery.Link);
        Assert.Equal("private@example.invalid", delivery.Email);
        Assert.Equal("/email-verification", delivery.Link!.AbsolutePath);
        var credential = delivery.Link.Fragment[1..];
        var pending = await service.ResolveAsync(credential, CancellationToken.None);
        Assert.False(pending!.Verified);
        Assert.NotNull(pending.Ticket);
        Assert.Null(pending.Email);
        Assert.Null(pending.Subject);
        Assert.Null(pending.Invitation);

        identity.Verified = true;
        var complete = await service.ResolveAsync(credential, CancellationToken.None);
        Assert.True(complete!.Verified);
        Assert.Equal("subject", complete.Subject);
        Assert.Equal("private@example.invalid", complete.Email);
        Assert.Equal(invite.Token, complete.Invitation);
        Assert.Null(complete.Ticket);

        invite.Accepted = true;
        Assert.Null(await service.ResolveAsync(credential, CancellationToken.None));
        invite.Accepted = false;
        invite.Active = false;
        Assert.Null(await service.ResolveAsync(credential, CancellationToken.None));
    }

    /// <summary>Checks a changed email, mismatched invitation, and expired credential cannot continue.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsInvalidInvitationChangedEmailAndExpiry()
    {
        var identity = new Identity();
        var invite = new Invitations();
        var protector = new VerificationHandoffProtector(new Keys());
        var delivery = new Delivery();
        var service = Service(identity, protector, delivery, invite);
        Assert.False(await service.SendAsync(Issuer, "subject", "invalid", CancellationToken.None));
        Assert.Null(delivery.Link);
        Assert.True(await service.SendAsync(Issuer, "subject", invite.Token, CancellationToken.None));
        var credential = delivery.Link!.Fragment[1..];
        identity.Email = "other@example.invalid";
        Assert.Null(await service.ResolveAsync(credential, CancellationToken.None));
        identity.Email = "private@example.invalid";
        var expired = await protector.ProtectAsync(new VerificationHandoff(Issuer, "subject", identity.Email,
            new Uri("https://issuer.example.invalid/verify"), null, Now), CancellationToken.None);
        Assert.Null(await service.ResolveAsync(expired, CancellationToken.None));
    }

    private static VerificationHandoffService Service(Identity identity, IVerificationHandoffProtector protector,
        Delivery delivery, Invitations invitations) => new(identity, new Tickets(), protector, delivery,
            new Clock(), new VerificationHandoffSettings(Issuer, new Uri("https://app.example.invalid/")), invitations);

    private sealed class Clock : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Identity : IIdentityProvider
    {
        public bool Verified { get; set; }
        public string Email { get; set; } = "private@example.invalid";
        /// <inheritdoc />
        public Task<IdentityProfile> GetProfileAsync(string issuer, string subject, CancellationToken cancellationToken) =>
            Task.FromResult(new IdentityProfile(issuer, subject, Email, Verified, "Example"));
    }

    private sealed class Tickets : IVerificationTicketProvider
    {
        /// <inheritdoc />
        public Task<Uri> CreateVerificationTicketAsync(string issuer, string subject, Uri resultUrl, int lifetimeSeconds,
            CancellationToken cancellationToken) => Task.FromResult(new Uri("https://issuer.example.invalid/verify?ticket=private"));
    }

    private sealed class Delivery : IVerificationDeliveryProvider
    {
        public string? Email { get; private set; }
        public Uri? Link { get; private set; }
        /// <inheritdoc />
        public Task SendAsync(string email, Uri link, CancellationToken cancellationToken)
        {
            Email = email;
            Link = link;
            return Task.CompletedTask;
        }
    }

    private sealed class Invitations : IInvitationPreparationStore
    {
        private readonly Guid id = Guid.NewGuid();
        private readonly byte[] secret = RandomNumberGenerator.GetBytes(32);
        public bool Active { get; set; } = true;
        public bool Accepted { get; set; }
        public string Token => InvitationToken.Encode(id, secret);
        /// <inheritdoc />
        public Task<InvitationPreparationData?> FindAsync(Guid invitationId, CancellationToken cancellationToken) =>
            Task.FromResult<InvitationPreparationData?>(Active && invitationId == id
                ? new("private@example.invalid", SHA256.HashData(secret), Accepted) : null);
    }

    private sealed class Keys : IInvitationEncryptionKeyProvider
    {
        private const string Version = "0123456789abcdef0123456789abcdef";
        private readonly byte[] value = RandomNumberGenerator.GetBytes(32);
        public byte[]? LastKey { get; private set; }
        /// <inheritdoc />
        public Task<InvitationEncryptionKey> GetOwnedActiveKeyAsync(CancellationToken cancellationToken)
        {
            LastKey = (byte[])value.Clone();
            return Task.FromResult(new InvitationEncryptionKey(Version, LastKey));
        }

        /// <inheritdoc />
        public Task<byte[]> GetOwnedKeyAsync(string version, CancellationToken cancellationToken)
        {
            Assert.Equal(Version, version);
            LastKey = (byte[])value.Clone();
            return Task.FromResult(LastKey);
        }
    }
}
