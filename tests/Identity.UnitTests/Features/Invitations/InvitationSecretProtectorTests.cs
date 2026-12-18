using System.Security.Cryptography;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Infrastructure.Security;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies invitation secret encryption and authentication.</summary>
public sealed class InvitationSecretProtectorTests
{
    /// <summary>Checks encryption round-trips with fresh nonces and clears owned key buffers.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RoundTripUsesFreshNoncesAndClearsOwnedKeys()
    {
        var provider = new TestKeyProvider();
        var protector = new InvitationSecretProtector(provider);
        var organization = Guid.NewGuid();
        var invitation = Guid.NewGuid();
        var message = Guid.NewGuid();
        var token = RandomNumberGenerator.GetBytes(32);
        var first = await protector.ProtectAsync(organization, invitation, message, token, CancellationToken.None);
        Assert.All(provider.LastIssued!, value => Assert.Equal(0, value));
        var second = await protector.ProtectAsync(organization, invitation, message, token, CancellationToken.None);
        Assert.NotEqual(first.Nonce, second.Nonce);
        Assert.NotEqual(token, first.Ciphertext);
        var plaintext = await protector.UnprotectAsync(organization, invitation, message, first, CancellationToken.None);
        Assert.Equal(token, plaintext);
        Assert.All(provider.LastIssued!, value => Assert.Equal(0, value));
        CryptographicOperations.ZeroMemory(plaintext);
    }

    /// <summary>Checks tampering or changing associated identifiers fails authentication.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task TamperingOrChangingTenantInvitationOrMessageFailsAuthentication()
    {
        var provider = new TestKeyProvider();
        var protector = new InvitationSecretProtector(provider);
        var organization = Guid.NewGuid();
        var invitation = Guid.NewGuid();
        var message = Guid.NewGuid();
        var protectedSecret = await protector.ProtectAsync(organization, invitation, message, RandomNumberGenerator.GetBytes(32), CancellationToken.None);
        await Assert.ThrowsAnyAsync<CryptographicException>(() => protector.UnprotectAsync(Guid.NewGuid(), invitation, message, protectedSecret, CancellationToken.None));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => protector.UnprotectAsync(organization, Guid.NewGuid(), message, protectedSecret, CancellationToken.None));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => protector.UnprotectAsync(organization, invitation, Guid.NewGuid(), protectedSecret, CancellationToken.None));
        protectedSecret.Ciphertext[0] ^= 1;
        await Assert.ThrowsAnyAsync<CryptographicException>(() => protector.UnprotectAsync(organization, invitation, message, protectedSecret, CancellationToken.None));
        Assert.All(provider.LastIssued!, value => Assert.Equal(0, value));
    }

    /// <summary>Checks malformed secrets, identifiers, and incorrect key lengths are rejected.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsMalformedSecretsAndIncorrectKeyLength()
    {
        var protector = new InvitationSecretProtector(new TestKeyProvider(64));
        await Assert.ThrowsAsync<InvalidOperationException>(() => protector.ProtectAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new byte[32], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => protector.ProtectAsync(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), new byte[32], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => protector.UnprotectAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            new ProtectedInvitationSecret("v1", new byte[11], new byte[32], new byte[16]), CancellationToken.None));
    }

    private sealed class TestKeyProvider(int length = 32) : IInvitationEncryptionKeyProvider
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(length);
        /// <summary>Gets the last owned key buffer issued to the protector.</summary>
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
