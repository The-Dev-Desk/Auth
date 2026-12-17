using System.Security.Cryptography;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Identity.Application.Features.Invitations.Secrets;
using Identity.Infrastructure.Security;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies Key Vault invitation keys, validation, and managed identity configuration.</summary>
public sealed class KeyVaultInvitationEncryptionKeyProviderTests
{
    private const string Version = "0123456789abcdef0123456789abcdef";
    private static readonly Uri VaultUri = new("https://example.vault.azure.net/");

    /// <summary>Checks active and versioned keys return independent owned buffers.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RetrievesActiveAndVersionedOwnedKeyBuffers()
    {
        var value = RandomNumberGenerator.GetBytes(32);
        var client = new StubClient(Secret(Convert.ToBase64String(value), Version));
        var provider = new KeyVaultInvitationEncryptionKeyProvider(client, "invitation-key", TimeProvider.System);

        var active = await provider.GetOwnedActiveKeyAsync(CancellationToken.None);
        var previous = await provider.GetOwnedKeyAsync(Version, CancellationToken.None);
        Assert.Equal(Version, active.Version);
        Assert.Equal(value, active.Value);
        Assert.Equal(value, previous);
        Assert.NotSame(active.Value, previous);
        Assert.Equal(new string?[] { null, Version }, client.RequestedVersions);
    }

    /// <summary>Checks invalid, disabled, expired, premature, and mismatched secrets are rejected.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsInvalidDisabledAndWrongVersionSecrets()
    {
        var invalidClient = new StubClient(Secret("not-base64", Version));
        var provider = new KeyVaultInvitationEncryptionKeyProvider(invalidClient, "invitation-key", TimeProvider.System);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => provider.GetOwnedActiveKeyAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => provider.GetOwnedKeyAsync("../../invalid", CancellationToken.None));

        var disabled = Secret(Convert.ToBase64String(new byte[32]), Version);
        disabled.Properties.Enabled = false;
        var disabledProvider = new KeyVaultInvitationEncryptionKeyProvider(new StubClient(disabled), "invitation-key", TimeProvider.System);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => disabledProvider.GetOwnedActiveKeyAsync(CancellationToken.None));

        var expired = Secret(Convert.ToBase64String(new byte[32]), Version);
        expired.Properties.ExpiresOn = DateTimeOffset.UtcNow.AddDays(-1);
        var expiredProvider = new KeyVaultInvitationEncryptionKeyProvider(new StubClient(expired), "invitation-key", TimeProvider.System);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => expiredProvider.GetOwnedKeyAsync(Version, CancellationToken.None));

        var future = Secret(Convert.ToBase64String(new byte[32]), Version);
        future.Properties.NotBefore = DateTimeOffset.UtcNow.AddDays(1);
        var futureProvider = new KeyVaultInvitationEncryptionKeyProvider(new StubClient(future), "invitation-key", TimeProvider.System);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => futureProvider.GetOwnedActiveKeyAsync(CancellationToken.None));

        var invalidVersion = new KeyVaultInvitationEncryptionKeyProvider(new StubClient(Secret(Convert.ToBase64String(new byte[32]), "invalid")), "invitation-key", TimeProvider.System);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => invalidVersion.GetOwnedActiveKeyAsync(CancellationToken.None));

        var tooShort = new KeyVaultInvitationEncryptionKeyProvider(new StubClient(Secret(Convert.ToBase64String(new byte[31]), Version)), "invitation-key", TimeProvider.System);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => tooShort.GetOwnedActiveKeyAsync(CancellationToken.None));

        var wrongProvider = new KeyVaultInvitationEncryptionKeyProvider(new StubClient(Secret(Convert.ToBase64String(new byte[32]), new string('a', 32))), "invitation-key", TimeProvider.System);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => wrongProvider.GetOwnedKeyAsync(Version, CancellationToken.None));
    }

    /// <summary>Checks vault failures do not expose response details.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReportsKeyVaultFailureWithoutExposingResponseDetails()
    {
        var provider = new KeyVaultInvitationEncryptionKeyProvider(new StubClient(new RequestFailedException(403, "sensitive detail")), "invitation-key", TimeProvider.System);
        var exception = await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => provider.GetOwnedActiveKeyAsync(CancellationToken.None));
        Assert.DoesNotContain("sensitive detail", exception.Message);
    }

    /// <summary>Checks managed identity creation rejects unsafe vault URIs.</summary>
    [Fact]
    public void ManagedIdentityFactoryRejectsUnsafeVaultUri()
    {
        Assert.Throws<ArgumentException>(() => KeyVaultInvitationEncryptionKeyProvider.CreateForManagedIdentity(new Uri("http://example.invalid/"), "invitation-key", TimeProvider.System));
        Assert.Throws<ArgumentException>(() => KeyVaultInvitationEncryptionKeyProvider.CreateForManagedIdentity(new Uri("https://example.invalid/path"), "invitation-key", TimeProvider.System));
    }

    /// <summary>Checks managed identity selection and client identifier validation.</summary>
    [Fact]
    public void ManagedIdentityFactoryAcceptsExplicitClientIdAndRejectsInvalidIds()
    {
        var uri = new Uri("https://example.vault.azure.net/");
        var clientId = Guid.NewGuid().ToString("D");
        Assert.NotNull(KeyVaultInvitationEncryptionKeyProvider.CreateForManagedIdentity(uri, "invitation-key", TimeProvider.System, clientId));
        Assert.NotNull(KeyVaultInvitationEncryptionKeyProvider.CreateForManagedIdentity(uri, "invitation-key", TimeProvider.System));
        Assert.Equal(ManagedIdentityId.FromUserAssignedClientId(clientId).ToString(), KeyVaultInvitationEncryptionKeyProvider.ResolveManagedIdentity(clientId).ToString());
        Assert.Equal(ManagedIdentityId.SystemAssigned.ToString(), KeyVaultInvitationEncryptionKeyProvider.ResolveManagedIdentity(null).ToString());
        Assert.NotEqual(KeyVaultInvitationEncryptionKeyProvider.ResolveManagedIdentity(null).ToString(), KeyVaultInvitationEncryptionKeyProvider.ResolveManagedIdentity(clientId).ToString());
        foreach (var id in new[] { "", "not-a-guid", Guid.Empty.ToString("D"), Guid.NewGuid().ToString("N") })
            Assert.Throws<ArgumentException>(() => KeyVaultInvitationEncryptionKeyProvider.CreateForManagedIdentity(uri, "invitation-key", TimeProvider.System, id));
    }

    /// <summary>Checks that Azure CLI credentials require explicit Development configuration.</summary>
    [Fact]
    public void AzureCliCredentialsAreRestrictedToDevelopment()
    {
        Assert.NotNull(KeyVaultInvitationEncryptionKeyProvider.Create(VaultUri, "invitation-key", TimeProvider.System, true, true));
        Assert.IsType<AzureCliCredential>(KeyVaultInvitationEncryptionKeyProvider.CreateCredential(true, true, null));
        Assert.IsType<ManagedIdentityCredential>(KeyVaultInvitationEncryptionKeyProvider.CreateCredential(false, true, null));
        Assert.IsType<ManagedIdentityCredential>(KeyVaultInvitationEncryptionKeyProvider.CreateCredential(false, false, null));
        Assert.Throws<InvalidOperationException>(() =>
            KeyVaultInvitationEncryptionKeyProvider.Create(VaultUri, "invitation-key", TimeProvider.System, true, false));
        Assert.Throws<InvalidOperationException>(() =>
            KeyVaultInvitationEncryptionKeyProvider.Create(VaultUri, "invitation-key", TimeProvider.System, true, true, Guid.NewGuid().ToString("D")));
        Assert.Throws<ArgumentException>(() =>
            KeyVaultInvitationEncryptionKeyProvider.Create(new Uri("http://example.invalid/"), "invitation-key", TimeProvider.System, true, true));
    }

    /// <summary>Checks AES-256 key length enforcement and sanitized vault failures.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task InvitationKeyProviderEnforcesAes256AndSanitizesVaultErrors()
    {
        var client = new StubClient(Secret(Convert.ToBase64String(new byte[32]), Version));
        var provider = new KeyVaultInvitationEncryptionKeyProvider(client, "invitation-key", TimeProvider.System);
        var active = await provider.GetOwnedActiveKeyAsync(CancellationToken.None);
        Assert.Equal(Version, active.Version);
        Assert.Equal(32, active.Value.Length);
        Assert.Equal(32, (await provider.GetOwnedKeyAsync(Version, CancellationToken.None)).Length);
        var invalid = new KeyVaultInvitationEncryptionKeyProvider(
            new StubClient(Secret(Convert.ToBase64String(new byte[48]), Version)), "invitation-key", TimeProvider.System);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => invalid.GetOwnedActiveKeyAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => invalid.GetOwnedKeyAsync(Version, CancellationToken.None));
        var unavailable = new KeyVaultInvitationEncryptionKeyProvider(
            new StubClient(new RequestFailedException(403, "private vault data")), "invitation-key", TimeProvider.System);
        var error = await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => unavailable.GetOwnedKeyAsync(Version, CancellationToken.None));
        Assert.DoesNotContain("private vault data", error.Message);
        await Assert.ThrowsAsync<InvitationEncryptionKeyUnavailableException>(() => provider.GetOwnedKeyAsync("invalid", CancellationToken.None));
    }

    private static KeyVaultSecret Secret(string value, string version)
    {
        var properties = SecretModelFactory.SecretProperties(new Uri(VaultUri, $"secrets/invitation-key/{version}"), VaultUri,
            "invitation-key", version, false, null, null, null, null);
        return SecretModelFactory.KeyVaultSecret(properties, value);
    }

    private sealed class StubClient : SecretClient
    {
        private readonly KeyVaultSecret? secret;
        private readonly RequestFailedException? error;
        /// <summary>Gets the requested secret versions.</summary>
        public List<string?> RequestedVersions { get; } = [];
        /// <summary>Creates a client returning the supplied secret.</summary>
        /// <param name="secret">The secret to return.</param>
        public StubClient(KeyVaultSecret secret) => this.secret = secret;
        /// <summary>Creates a client that throws the supplied error.</summary>
        /// <param name="error">The failure to throw.</param>
        public StubClient(RequestFailedException error) => this.error = error;
        /// <inheritdoc />
        public override Task<Response<KeyVaultSecret>> GetSecretAsync(string name, string? version = null, CancellationToken cancellationToken = default)
        {
            RequestedVersions.Add(version);
            if (error is not null) throw error;

            return Task.FromResult(Response.FromValue(secret!, new StubResponse()));
        }
    }

    private sealed class StubResponse : Response
    {
        /// <inheritdoc />
        public override int Status => 200;
        /// <inheritdoc />
        public override string ReasonPhrase => "OK";
        /// <inheritdoc />
        public override Stream? ContentStream { get; set; }
        /// <inheritdoc />
        public override string ClientRequestId { get; set; } = "test";
        /// <inheritdoc />
        public override void Dispose() { }
        /// <inheritdoc />
        protected override bool ContainsHeader(string name) => false;
        /// <inheritdoc />
        protected override IEnumerable<HttpHeader> EnumerateHeaders() => [];
        /// <inheritdoc />
        protected override bool TryGetHeader(string name, out string value) { value = null!; return false; }
        /// <inheritdoc />
        protected override bool TryGetHeaderValues(string name, out IEnumerable<string> values) { values = null!; return false; }
    }
}
