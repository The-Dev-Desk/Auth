# SendGrid and invitations

## SendGrid and invitation delivery

### 1. Configure SendGrid

1. Create a SendGrid account and protect administrative access with MFA.
2. Under **Settings > Sender Authentication**, complete Domain Authentication for your sending domain. Single Sender Verification is suitable for initial testing only; complete its verification email before sending.
3. Create a **Restricted Access API key** with **Mail Send > Full Access** only. Store it as `Worker:SendGridApiKey` through a secure source; do not use or expose an account-wide key.
4. Set `Worker:SendGridSenderEmail` to the verified sender address. Review provider tracking, retention, and logging settings. The adapter sends plaintext links and disables click/open tracking per message.

A SendGrid HTTP `202` means accepted for processing, **not delivered**. The worker retries transient failures with bounded backoff. Crashes and timeouts can produce duplicate emails; invitation acceptance remains single-use. Revocation cannot recall an email already in flight.

References: [sender verification](https://www.twilio.com/docs/sendgrid/ui/sending-email/sender-verification), [domain authentication](https://www.twilio.com/docs/sendgrid/ui/account-and-settings/how-to-set-up-domain-authentication), and [API keys](https://www.twilio.com/docs/sendgrid/ui/account-and-settings/api-keys).

### 2. Provision the invitation encryption key

1. Create a dedicated Azure Key Vault **secret** containing base64-encoded cryptographically random data of **exactly 32 bytes**. It is an encryption key, not the SendGrid API key or an invitation token.
2. Give separate API and worker managed identities access only to this secret. The [Terraform configuration](../infra/terraform/README.md) models secret-scoped grants; provision the value separately.
3. Configure the same vault and secret name in the API and worker. For user-assigned identities, set each host's `KeyVaultManagedIdentityClientId` to its own identity Client ID.
4. Keep old secret versions enabled and recoverable until every delivery secret encrypted with them has been removed. Include key recovery in backup/restore planning.

**Local limitation:** the current Key Vault adapter uses `ManagedIdentityCredential`, not a developer credential chain. An ordinary desktop `az login` is insufficient. Enable real invitation delivery on a managed-identity-enabled host with working vault networking and permissions; local automated tests use fakes. No plaintext key or developer-authentication fallback is configured.

### 3. Configure the worker, then enable API invitations

The worker loads .NET appsettings from its working directory. Create a non-secret `src\Identity.Worker\appsettings.Development.json` for a managed-identity-enabled development host, or supply equivalent environment variables:

```json
{
  "Worker": {
    "InvitationDeliveryEnabled": true,
    "MaintenanceEnabled": true,
    "MonitoringEnabled": true,
    "KeyVaultUri": "https://your-vault.vault.azure.net/",
    "InvitationKeySecretName": "invitation-encryption-key",
    "AcceptanceUri": "https://console.example.com/invitations/accept",
    "SendGridSenderEmail": "invitations@example.com",
    "InvitationMaxAttempts": 5
  },
  "ConnectionStrings": {
    "Identity": ""
  }
}
```

The empty worker connection is intentional: supply the full restricted connection and SendGrid key separately, then start from the worker directory so the JSON file is discovered:

```powershell
$env:DOTNET_ENVIRONMENT = 'Development'
$env:ConnectionStrings__Identity = Read-Host -MaskInput 'Full restricted worker SQL connection string'
$env:Worker__SendGridApiKey = Read-Host -MaskInput 'SendGrid Mail Send API key'
Push-Location .\src\Identity.Worker
try { dotnet run } finally { Pop-Location }
```

Use the `WorkerRuntime` identity for that SQL connection, not the API or migration identity. For Azure hosting, use your platform's secure configuration/secret references and managed-identity SQL connection instead of development credentials.

After verifying the worker's configuration, add the following API settings and restart the API:

```json
{
  "Iam": {
    "InvitationsEnabled": true,
    "KeyVaultUri": "https://your-vault.vault.azure.net/",
    "KeyVaultInvitationKeySecretName": "invitation-encryption-key"
  }
}
```

These JSON snippets are merged examples, not replacements for the other required settings. Do not commit secrets or environment-specific private configuration. SQL and Key Vault identity selection are separate settings.

### 4. Configure the acceptance frontend

`Worker:AcceptanceUri` must be a controlled HTTPS URL without credentials, query, or fragment. See [web setup](../web/README.md) for the SPA's acceptance route. The email places the invitation token in the URL **fragment**, not a query string.

Your frontend must securely read the fragment, remove it from browser history, authenticate the invited user through Auth0, and send the token in the JSON body of `POST /v1/invitations/accept` with that user's access token. The provider-verified email must match the invitation; accepting an administrator invitation also requires MFA when enforcement is enabled. Do not put invitation links/tokens in logs, analytics, query strings, or referrers. Creation responses never return the secret.
