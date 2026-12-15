using System.Security.Cryptography;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Identity.Application.Features.Invitations.Secrets;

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
        => Create(vaultUri, secretName, timeProvider, false, false, managedIdentityClientId);

    /// <summary>Creates a provider using managed identity, or explicitly selected Azure CLI credentials in Development.</summary>
    /// <param name="vaultUri">The HTTPS origin of the vault.</param>
    /// <param name="secretName">The name of the secret containing the key.</param>
    /// <param name="timeProvider">The clock used to check secret validity.</param>
    /// <param name="useAzureCliCredential">Whether to use Azure CLI credentials instead of managed identity.</param>
    /// <param name="isDevelopment">Whether the host is running in Development.</param>
    /// <param name="managedIdentityClientId">The optional user-assigned managed identity client ID.</param>
    /// <returns>The configured key provider.</returns>
    /// <exception cref="InvalidOperationException">Azure CLI credentials are requested outside Development or with a managed identity client ID.</exception>
    /// <exception cref="ArgumentException">The vault URI, secret name, or managed identity client ID is invalid.</exception>
    public static KeyVaultInvitationEncryptionKeyProvider Create(Uri vaultUri, string secretName, TimeProvider timeProvider,
        bool useAzureCliCredential, bool isDevelopment, string? managedIdentityClientId = null)
    {
        ArgumentNullException.ThrowIfNull(vaultUri);

        if (!vaultUri.IsAbsoluteUri || vaultUri.Scheme != Uri.UriSchemeHttps || vaultUri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(vaultUri.Query) || !string.IsNullOrEmpty(vaultUri.Fragment) || !string.IsNullOrEmpty(vaultUri.UserInfo))
            throw new ArgumentException("The Key Vault URI must be an HTTPS origin.", nameof(vaultUri));

        var credential = CreateCredential(useAzureCliCredential, isDevelopment, managedIdentityClientId);
        var options = new SecretClientOptions();
        options.Retry.Mode = RetryMode.Exponential;
        options.Retry.MaxRetries = 3;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(10);
        return new KeyVaultInvitationEncryptionKeyProvider(
            new SecretClient(vaultUri, credential, options), secretName, timeProvider);
    }

    /// <summary>Selects the explicitly configured credential without a fallback chain.</summary>
    /// <param name="useAzureCliCredential">Whether to use Azure CLI credentials.</param>
    /// <param name="isDevelopment">Whether the host is running in Development.</param>
    /// <param name="managedIdentityClientId">The optional user-assigned managed identity client ID.</param>
    /// <returns>The selected Azure credential.</returns>
    internal static TokenCredential CreateCredential(bool useAzureCliCredential, bool isDevelopment, string? managedIdentityClientId)
    {
        if (useAzureCliCredential && !isDevelopment)
            throw new InvalidOperationException("Azure CLI credentials for invitation keys are permitted only in Development.");

        if (useAzureCliCredential && managedIdentityClientId is not null)
            throw new InvalidOperationException("An Azure CLI credential cannot be combined with a managed identity client ID.");

        return useAzureCliCredential
            ? new AzureCliCredential()
            : new ManagedIdentityCredential(new ManagedIdentityCredentialOptions(ResolveManagedIdentity(managedIdentityClientId)));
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
