using System.Security.Cryptography;
using Identity.Application.Features.Invitations.Secrets;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;

namespace Identity.Infrastructure.Security;

/// <summary>Retrieves versioned invitation encryption keys from Azure Key Vault.</summary>
public sealed class KeyVaultInvitationEncryptionKeyProvider : IInvitationEncryptionKeyProvider
{
    private readonly SecretClient client;
    private readonly string secretName;
    private readonly TimeProvider timeProvider;

    /// <summary>Creates a provider for the specified Key Vault secret.</summary>
    /// <param name="client">The Key Vault secret client.</param>
    /// <param name="secretName">The name of the secret containing the key.</param>
    /// <param name="timeProvider">The clock used to check secret validity.</param>
    public KeyVaultInvitationEncryptionKeyProvider(SecretClient client, string secretName, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (secretName is not { Length: > 0 and <= 127 } || !secretName.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            throw new ArgumentException("The Key Vault secret name is invalid.", nameof(secretName));

        this.client = client;
        this.secretName = secretName;
        this.timeProvider = timeProvider;
    }

    /// <summary>Creates a Key Vault provider authenticated with a managed identity.</summary>
    /// <param name="vaultUri">The HTTPS origin of the vault.</param>
    /// <param name="secretName">The name of the secret containing the key.</param>
    /// <param name="timeProvider">The clock used to check secret validity.</param>
    /// <param name="managedIdentityClientId">The user-assigned identity client ID, or null for the system-assigned identity.</param>
    /// <returns>The configured key provider.</returns>
    public static KeyVaultInvitationEncryptionKeyProvider CreateForManagedIdentity(Uri vaultUri, string secretName,
        TimeProvider timeProvider, string? managedIdentityClientId = null)
    {
        ArgumentNullException.ThrowIfNull(vaultUri);

        if (!vaultUri.IsAbsoluteUri || vaultUri.Scheme != Uri.UriSchemeHttps || vaultUri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(vaultUri.Query) || !string.IsNullOrEmpty(vaultUri.Fragment) || !string.IsNullOrEmpty(vaultUri.UserInfo))
            throw new ArgumentException("The Key Vault URI must be an HTTPS origin.", nameof(vaultUri));

        var identity = ResolveManagedIdentity(managedIdentityClientId);
        var options = new SecretClientOptions();
        options.Retry.Mode = RetryMode.Exponential;
        options.Retry.MaxRetries = 3;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(10);
        return new KeyVaultInvitationEncryptionKeyProvider(
            new SecretClient(vaultUri, new ManagedIdentityCredential(new ManagedIdentityCredentialOptions(identity)), options), secretName, timeProvider);
    }

    /// <summary>Resolves the system-assigned identity or validates a user-assigned identity client identifier.</summary>
    /// <param name="managedIdentityClientId">The user-assigned client ID, or null for the system-assigned identity.</param>
    /// <returns>The managed identity selection.</returns>
    internal static ManagedIdentityId ResolveManagedIdentity(string? managedIdentityClientId)
    {
        if (managedIdentityClientId is null)
            return ManagedIdentityId.SystemAssigned;

        if (!Guid.TryParseExact(managedIdentityClientId, "D", out var clientId) || clientId == Guid.Empty)
            throw new ArgumentException("The managed identity client ID must be a nonempty GUID.", nameof(managedIdentityClientId));

        return ManagedIdentityId.FromUserAssignedClientId(managedIdentityClientId);
    }

    /// <inheritdoc />
    public async Task<InvitationEncryptionKey> GetOwnedActiveKeyAsync(CancellationToken cancellationToken)
    {
        var secret = await GetSecretAsync(null, cancellationToken);
        var version = secret.Properties.Version;
        if (!IsVersion(version))
            throw new InvitationEncryptionKeyUnavailableException("The active invitation encryption key version is invalid.");

        return new InvitationEncryptionKey(version, Decode(secret));
    }

    /// <inheritdoc />
    public async Task<byte[]> GetOwnedKeyAsync(string version, CancellationToken cancellationToken)
    {
        if (!IsVersion(version))
            throw new InvitationEncryptionKeyUnavailableException("The stored invitation encryption key version is invalid.");

        var secret = await GetSecretAsync(version, cancellationToken);
        if (!string.Equals(secret.Properties.Version, version, StringComparison.OrdinalIgnoreCase))
            throw new InvitationEncryptionKeyUnavailableException("Key Vault returned an unexpected invitation encryption key version.");

        return Decode(secret);
    }

    private async Task<KeyVaultSecret> GetSecretAsync(string? version, CancellationToken cancellationToken)
    {
        try
        {
            var secret = (await client.GetSecretAsync(secretName, version, cancellationToken)).Value;
            var now = timeProvider.GetUtcNow();
            if (secret.Properties.Enabled == false || secret.Properties.NotBefore > now || secret.Properties.ExpiresOn <= now)
                throw new InvitationEncryptionKeyUnavailableException("The requested invitation encryption key is not active.");

            return secret;
        }
        catch (RequestFailedException)
        {
            throw new InvitationEncryptionKeyUnavailableException("Key Vault could not provide the invitation encryption key.");
        }
        catch (AuthenticationFailedException)
        {
            throw new InvitationEncryptionKeyUnavailableException("The configured credential could not authenticate to Key Vault.");
        }
    }

    private static byte[] Decode(KeyVaultSecret secret)
    {
        var bytes = new byte[32];
        if (secret.Value is not { Length: >= 44 and <= 88 } ||
            !Convert.TryFromBase64String(secret.Value, bytes, out var length) || length != bytes.Length)
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw new InvitationEncryptionKeyUnavailableException("The invitation encryption key must contain exactly 32 base64-encoded bytes.");
        }

        return bytes;
    }

    private static bool IsVersion(string? value) => value is { Length: 32 } && value.All(char.IsAsciiHexDigit);
}
