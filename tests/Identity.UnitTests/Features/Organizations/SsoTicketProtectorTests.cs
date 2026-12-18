using System.Security.Cryptography;
using System.Text;
using Identity.Infrastructure.Security;
using Xunit;

namespace Identity.UnitTests.Features.Organizations;

/// <summary>Verifies setup ticket encryption and its ownership binding.</summary>
public sealed class SsoTicketProtectorTests
{
    /// <summary>Ticket URLs round-trip without storing their plaintext and use fresh nonces.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ProtectsAndRecoversTicket()
    {
        var keys = new TestKeys();
        var protector = new SsoTicketProtector(keys);
        var organization = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var id = Guid.NewGuid();
        var ticket = new Uri("https://identity.example.invalid/self-service/connections-flow?ticket=secret");
        var first = await protector.ProtectAsync(organization, actor, id, ticket, CancellationToken.None);
        Assert.All(keys.LastIssued!, value => Assert.Equal(0, value));
        var second = await protector.ProtectAsync(organization, actor, id, ticket, CancellationToken.None);
        Assert.NotEqual(first.Nonce, second.Nonce);
        Assert.DoesNotContain("secret", Encoding.UTF8.GetString(first.Ciphertext), StringComparison.Ordinal);
        Assert.Equal(ticket, await protector.UnprotectAsync(organization, actor, id, first, CancellationToken.None));
        Assert.All(keys.LastIssued!, value => Assert.Equal(0, value));
    }

    /// <summary>Changing the owner, record, or ciphertext fails authenticated decryption.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsChangedOwnershipAndTampering()
    {
        var protector = new SsoTicketProtector(new TestKeys());
        var organization = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var id = Guid.NewGuid();
        var secret = await protector.ProtectAsync(organization, actor, id,
            new Uri("https://identity.example.invalid/setup?ticket=secret"), CancellationToken.None);
        await Assert.ThrowsAnyAsync<CryptographicException>(() => protector.UnprotectAsync(Guid.NewGuid(), actor, id, secret, CancellationToken.None));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => protector.UnprotectAsync(organization, Guid.NewGuid(), id, secret, CancellationToken.None));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => protector.UnprotectAsync(organization, actor, Guid.NewGuid(), secret, CancellationToken.None));
        secret.Ciphertext[0] ^= 1;
        await Assert.ThrowsAnyAsync<CryptographicException>(() => protector.UnprotectAsync(organization, actor, id, secret, CancellationToken.None));
    }

    private sealed class TestKeys : IInvitationEncryptionKeyProvider
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        public byte[]? LastIssued { get; private set; }
        /// <inheritdoc />
        public Task<InvitationEncryptionKey> GetOwnedActiveKeyAsync(CancellationToken cancellationToken)
        {
            LastIssued = (byte[])key.Clone();
            return Task.FromResult(new InvitationEncryptionKey("v1", LastIssued));
        }
        /// <inheritdoc />
        public Task<byte[]> GetOwnedKeyAsync(string version, CancellationToken cancellationToken)
        {
            Assert.Equal("v1", version);
            LastIssued = (byte[])key.Clone();
            return Task.FromResult(LastIssued);
        }
    }
}
