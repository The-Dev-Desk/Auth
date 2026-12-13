# Identity

A multi-tenant identity and access management backend for SaaS applications, built with .NET 10 and EF Core. Auth0 handles hosted login, password reset, and optional MFA; Identity owns organizations, memberships, permissions, invitations, and audit records. SendGrid delivers invitation emails through a durable SQL-backed worker.

> **Status: pre-release.** Local builds and automated tests do not establish production readiness. Do not use this implementation to protect real applications or user data until the target-environment checks in [ARCHITECTURE.md](ARCHITECTURE.md) are complete. The [web SPA](web/README.md) is also pre-release; live provider verification and a verified Azure deployment are not included.

## Contents

- [What is included](#what-is-included)
- [Prerequisites](#prerequisites)
- [Local setup](#local-setup)
- [SQL Database setup](#sql-database-setup)
- [Auth0 setup](#auth0-setup)
- [API configuration](#api-configuration)
- [SendGrid and invitation delivery](#sendgrid-and-invitation-delivery)
- [Calling the API](#calling-the-api)
- [Configuration reference](#configuration-reference)
- [Testing](#testing)
- [Operations and deployment](#operations-and-deployment)
- [Contributing](#contributing)
- [Troubleshooting](#troubleshooting)

## What is included

The first-release topology is **one API, one SQL Database, and one worker**, not independently deployed domain services.

| Component | Responsibility |
|---|---|
| Identity API | Current-state tenant authorization, organization and membership workflows, and HTTP contracts |
| Auth0 | Universal Login, password reset, email verification signals, and MFA |
| SQL Server / Azure SQL Database | Business state, transactional audit, idempotency, and durable invitation delivery state |
| Identity worker | Invitation delivery, bounded retries, optional maintenance, monitoring, and Auth0 log ingestion |
| Azure Key Vault | Versioned invitation encryption keys accessible through managed identity |
| SendGrid | Sending plaintext invitation emails with click and open tracking disabled |

Fixed roles are `Owner`, `Admin`, `Manager`, `User`, and `ReadOnly`. Permission checks use current database membership and grants, not client-supplied roles. See [the architecture](ARCHITECTURE.md#organizations-membership-and-permissions) for the role matrix and invariants.

API keys, webhooks, impersonation, and platform administration/recovery HTTP endpoints are **not supported in this release**. Unknown legacy configuration cannot enable them. There is no local login endpoint or password collection.

## Prerequisites

- A supported [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- PowerShell 7 for the commands and validation scripts below.
- Windows SQL Server LocalDB or another SQL Server instance for local development; Docker with Linux containers is required for integration tests and the container-based hosts.
- An Auth0 tenant and a separate browser/native application to obtain end-user tokens.
- For invitations: a SendGrid account, an HTTPS acceptance frontend, and a managed-identity-enabled host with access to Azure Key Vault.
- For Azure template validation: Azure CLI and the Bicep compiler version pinned in [CI](.github/workflows/ci.yml).

## Local setup

Run commands from the repository root. Open `Identity.sln` in Visual Studio, or use the CLI:

The solution, projects, namespaces, and EF context were renamed from `Auth` to `Identity`. **Configuration is breaking:** replace `ConnectionStrings:Auth` and `ConnectionStrings:AuthProviderLogs` with `ConnectionStrings:Identity` and `ConnectionStrings:IdentityProviderLogs`; replace `AUTH_MIGRATION_CONNECTION` and `AUTH_MIGRATION_REQUIRE_VERIFY_FULL` with `IDENTITY_MIGRATION_CONNECTION` and `IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL`. Compose also uses `IDENTITY_API_CONNECTION`, `IDENTITY_WORKER_CONNECTION`, and `IDENTITY_PROVIDER_LOG_CONNECTION` instead of their `AUTH_` counterparts. There is no automatic fallback to the old keys. Update user secrets, environment variables, secret references, automation, and logging filters. API routes, runtime SQL role names, and the API user-secrets ID remain unchanged.

New deployments use database `Identity` (script tests use `identitycheck`). Changing this name or its capitalization **does not rename, copy, or migrate an existing physical database or its data**. Existing `identity` databases retain their name; depending on the SQL Server instance collation, `Identity` may refer to the same database or a different one. Verify the target and plan a controlled rename or migration with backup, permissions and connection-string updates; do not point mixed versions at separate empty databases. Azure foundation deployment declares an `Identity` database rather than moving an existing `auth` database. Compose now defaults to project `identity`, so its default database volume differs from the old project's volume; explicitly plan any data migration or volume selection. Preserve the existing migration history and catalog seed IDs.

During a mixed-version rollout, provide the appropriate old and new configuration keys to their respective versions and target the **same physical database**. New code acquires legacy `Auth.Database.Core` and `Auth.ProviderLog.*` locks first, then `Identity.Database.Core` and `Identity.ProviderLog.*`; retain this bridge while old clients or stored procedures exist. Previously installed `dbo.usp_LockCore` retains its old definition because editing the initial migration does not update an applied database; a reviewed forward migration is required to change it. Never switch to Identity-only locking while any client or stored procedure relies on legacy locks.

The security-failure alert now matches `IDENTITY_SECURITY_FAILURE`, not `AUTH_SECURITY_FAILURE`; coordinate the API and alert rollout or temporarily monitor both markers so old-version failures are not missed. Azure image references are `identity-api`, `identity-worker`, and `identity-migrate`, and the default alert resource name changes; update image publication, alert routing, and any external references.

Problem response `type` URNs are a public API change: `urn:auth:errors:*` becomes `urn:identity:errors:*`. Consumers that match problem types must accept the new URNs; during a rolling upgrade, accept both prefixes until all old instances are retired. HTTP routes are unchanged.

```powershell
dotnet restore .\Identity.sln
dotnet tool restore
dotnet build .\Identity.sln
dotnet dev-certs https --trust
dotnet run --project .\src\Identity.Api\Identity.Api.csproj --launch-profile https
```

The HTTPS development API listens at `https://localhost:7225`. The generated OpenAPI document is at `/openapi/v1.json` in Development; no Swagger UI is configured. IAM is disabled by default, so `/v1` feature routes are absent until [SQL](#sql-database-setup) and [Auth0](#auth0-setup) are configured. `/health` and `/alive` are available in Development; readiness includes SQL connectivity when IAM is enabled.

Two optional development hosts are provided. Both use a SQL Server container, not Windows LocalDB:

- **Aspire:** select `src\Identity.AppHost` as the startup project. It models SQL Server, migration, API, and worker resources. A full AppHost launch has not been verified.
- **Compose:** [compose.yml](compose.yml) models the same baseline. `docker compose up --build` requires `MSSQL_SA_PASSWORD` and `IDENTITY_MIGRATION_CONNECTION` from an untracked secret source. The migration connection uses server `database`, database `Identity`, and local migration credentials. API and database ports are bound to localhost; IAM and worker processing are off by default. The HTTP-only API container requires a separately configured TLS edge before using `/v1` routes.

## SQL Database setup

### 1. Start a development SQL Server

#### Option A: Windows LocalDB

Run the API and worker directly on Windows under the Windows account that owns or can access the LocalDB instance. Check the instance and start it if necessary:

```powershell
SqlLocalDB.exe info MSSQLLocalDB
SqlLocalDB.exe start MSSQLLocalDB
```

A local Windows-authenticated connection string for a database named `Identity` is:

```text
Server=(localdb)\MSSQLLocalDB;Database=Identity;Integrated Security=True;Encrypt=True;TrustServerCertificate=True
```

Substitute your database name if needed. LocalDB is Windows-only and is not reachable as `(localdb)\MSSQLLocalDB` from the Linux containers used by Compose or the Aspire migration resource. Those hosts use their own containerized SQL Server instead. Docker is still required for the integration tests.

#### Option B: SQL Server in Compose

The default host port in Compose is `14333`. Set both required variables before starting only the database, because Compose interpolates the complete file:

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host -MaskInput 'Choose a strong local SQL administrator password'
$env:IDENTITY_MIGRATION_CONNECTION = Read-Host -MaskInput 'Compose migration connection string (server database,1433; database Identity)'
docker compose up -d database
docker compose ps database
```

The Compose migration connection has this shape; replace the placeholder only in your secret source:

```text
Server=database,1433;Database=Identity;User ID=sa;Password=<local-password>;Encrypt=True;TrustServerCertificate=True
```

Use the local SQL administrator only for development database setup and migration, not as the API or worker runtime identity. If using another SQL Server instance, skip the container and substitute its server and port.

### 2. Apply migrations

EF tooling reads **`IDENTITY_MIGRATION_CONNECTION`**, not the API's appsettings connection. For Windows LocalDB, the following uses Windows authentication and the `Identity` database:

```powershell
$env:IDENTITY_MIGRATION_CONNECTION = 'Server=(localdb)\MSSQLLocalDB;Database=Identity;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
$env:IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL = 'false'
dotnet ef database update --project .\src\Identity.Infrastructure\Identity.Infrastructure.csproj --context Identity.Infrastructure.Persistence.Database.IdentityDbContext --no-build
Remove-Item Env:\IDENTITY_MIGRATION_CONNECTION
Remove-Item Env:\IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL
```

For a CLI migration against the Compose database from your machine, use server `127.0.0.1,14333` instead:

```powershell
$env:IDENTITY_MIGRATION_CONNECTION = Read-Host -MaskInput 'Host migration connection string (server 127.0.0.1,14333; database Identity)'
$env:IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL = 'false'
dotnet ef database update --project .\src\Identity.Infrastructure\Identity.Infrastructure.csproj --context Identity.Infrastructure.Persistence.Database.IdentityDbContext --no-build
Remove-Item Env:\IDENTITY_MIGRATION_CONNECTION
Remove-Item Env:\IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL
```

`TrustServerCertificate=True` and the disabled verification requirement are **only for local development**, such as LocalDB or the self-signed SQL container. For Azure or other non-development environments, set `IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL=true`, use `Encrypt=True;TrustServerCertificate=False`, and use a separately privileged migration identity. The API does not automatically apply production migrations. The initial migration is intended for a new database; never reset an applied production migration history.

### 3. Provision runtime identities

The migration creates `ApiRuntime`, `WorkerRuntime`, and `ProviderLogRuntime` roles. `ApiRuntime` includes the shared `CoreRuntime` role. Provision distinct database users and grant only the corresponding runtime role; do not grant `db_owner` or direct protected-table mutation rights.

For Windows LocalDB, the instance owner normally has administrative privileges. Using that same Windows account for migration, API, and worker is convenient for local development but does **not** validate the restricted runtime roles or separation of identities. Use separately provisioned identities on SQL Server or Azure SQL to verify those security boundaries; the integration tests also exercise restricted database identities.

For local SQL authentication, create separate logins in `master` using your SQL administration tool, then users in `Identity`. The following is a template, not a script with usable credentials:

```sql
USE [master];
CREATE LOGIN [identity_api_local] WITH PASSWORD = '<unique-api-password>';
CREATE LOGIN [identity_worker_local] WITH PASSWORD = '<unique-worker-password>';
USE [Identity];
CREATE USER [identity_api_local] FOR LOGIN [identity_api_local];
CREATE USER [identity_worker_local] FOR LOGIN [identity_worker_local];
ALTER ROLE ApiRuntime ADD MEMBER [identity_api_local];
ALTER ROLE WorkerRuntime ADD MEMBER [identity_worker_local];
```

Keep passwords in a secure local source, not committed SQL files. Add a distinct `ProviderLogRuntime` user only if log ingestion is enabled.

For **Azure SQL**, configure an Entra administrator and managed identities. An authorized administrator must separately create each contained user, verify that it maps to the intended identity, and grant its role:

```sql
CREATE USER [<api-managed-identity-name>] FROM EXTERNAL PROVIDER;
ALTER ROLE ApiRuntime ADD MEMBER [<api-managed-identity-name>];
```

Repeat with distinct worker and provider-log identities and their roles. Resolve duplicate Entra display names using Azure SQL's supported object-ID syntax. Migration privileges are separate and should be time-limited. Azure management-plane RBAC alone does not provision SQL users or grant database permissions.

A user-assigned managed-identity runtime connection has this shape:

```text
Server=tcp:<server>.database.windows.net,1433;Database=Identity;Authentication=Active Directory Managed Identity;User ID=<identity-client-id>;Encrypt=True;TrustServerCertificate=False
```

Verify private networking, DNS, effective database permissions, backups, and restore before release. See [Azure SQL managed identity authentication](https://learn.microsoft.com/en-us/sql/connect/ado-net/sql/azure-active-directory-authentication?view=sql-server-ver17).

## Auth0 setup

### 1. Register the API and end-user application

1. In the Auth0 Dashboard, create an **API** with a stable Identifier, such as `https://identity-api.example.com`, and **RS256** signing. The Identifier becomes `Iam:Audience`; it is not necessarily the API's listening URL. Keep an existing Identifier unchanged unless its consumers and provider configuration are migrated together.
2. Create a **Single Page Application** or the appropriate native/web application for your frontend. Configure its exact allowed callback URLs, logout URLs, and web origins. These belong to your frontend, not the Identity API.
3. Use an Auth0 client SDK and **Universal Login** with the authorization code flow and PKCE for public clients. Request an access token for the API Identifier. Use the **access token**, not an ID token, when calling Identity.
4. Enable email verification in your identity connection and verify the user's email before onboarding or invitation acceptance. The backend retrieves the trusted profile from Auth0; client-submitted email or verification flags are not accepted.

The issuer is the exact HTTPS origin ending in `/`, for example `https://your-tenant.us.auth0.com/`. If using a custom domain, verify that token issuer, discovery, audience, and Management API access are consistent. Do not assume similar-looking issuers are interchangeable.

### 2. Create a server-side Management API client

Create a separate **Machine to Machine application**, authorize it for the **Auth0 Management API**, and grant only `read:users` for profile lookup. Store its Client ID in `Iam:Auth0ClientId` and its Client Secret in a secure configuration source. These are **not** your frontend application's credentials, and its secret must never be shipped to a browser.

A machine-to-machine token is used internally for profile lookup; it is not a substitute for the human bearer token required by administrative workflows.

### 3. Configure the MFA policy

The local Development configuration sets `Iam:TenantMfaRequired` to `false` for the MVP because the current Auth0 plan does not provide the required MFA factors. This allows allowed end-user clients to perform administrative actions without MFA; a stolen password can therefore be sufficient to compromise an organization. Use test accounts and data only. **MFA remains a release gate for real users and data.** The API logs a warning when enforcement is disabled.

Outside that Development configuration, enforcement defaults to `true`. `Iam:TenantMfaClaimNamespace` and `Iam:TenantMfaAllowedClients` remain required in either mode: the latter restricts protected actions to allowed, non-delegated human clients. Disabling MFA does not disable bearer validation, verified-email checks, or tenant authorization. When enforcement is enabled, configure Auth0 as follows:

1. Configure Auth0's hosted MFA policy to require MFA for administrators and users exercising delegated administrative permissions. Verify supported OTP or WebAuthn enrollment and login behavior with your tenant's plan and settings.
2. Create a **Post Login Action** using [step-up-evidence.js](infra/auth0/step-up-evidence.js).
3. Add these Action secrets:

   | Action secret | Value |
   |---|---|
   | `STEP_UP_AUDIENCE` | The exact API Identifier used by `Iam:Audience` |
   | `STEP_UP_NAMESPACE` | A canonical HTTPS namespace ending in `/`, such as `https://claims.example.com/auth/` |
   | `STEP_UP_CLIENT_IDS` | Comma-separated end-user application Client IDs allowed to receive MFA evidence |

4. Deploy the Action and attach it to the **Login flow**. Configure the same namespace and Client IDs in `Iam:TenantMfaClaimNamespace` and `Iam:TenantMfaAllowedClients`.
5. Sign in interactively with MFA and verify the access token contains the Action's namespaced `mfa_at` and `mfa_factor` claims. Do not copy tokens into public JWT inspection sites or logs.

The Action records provider-issued evidence; **it does not itself enable or enforce MFA**. When enforcement is enabled, administrative access, organization creation, and administrator invitation acceptance require supported evidence no older than 12 hours. Refresh-token exchanges do not receive these Action claims; reauthenticate interactively when needed. Missing, stale, future, duplicated, or unsupported evidence fails closed. Verify the actual tenant behavior before release.

References: [Auth0 API registration](https://auth0.com/docs/get-started/apis), [authorization code with PKCE](https://auth0.com/docs/get-started/authentication-and-authorization-flow/authorization-code-flow-with-pkce/call-your-api-using-the-authorization-code-flow-with-pkce), [Management API access tokens](https://auth0.com/docs/secure/tokens/access-tokens/management-api-access-tokens), and [MFA](https://auth0.com/docs/secure/multi-factor-authentication).

## API configuration

.NET configuration uses `Section:Key` names in JSON and user secrets, or `Section__Key` names in environment variables. Environment variables override JSON. Keep real credentials out of every tracked appsettings file; user secrets are development-only and are not encrypted.

Merge this **non-secret example** into `src\Identity.Api\appsettings.Development.json`, replacing the public identifiers:

```json
{
  "Iam": {
    "Enabled": true,
    "Issuer": "https://your-tenant.us.auth0.com/",
    "Audience": "https://identity-api.example.com",
    "Auth0ClientId": "YOUR_MANAGEMENT_CLIENT_ID",
    "TenantMfaRequired": false,
    "TenantMfaClaimNamespace": "https://claims.example.com/auth/",
    "TenantMfaAllowedClients": ["YOUR_BROWSER_CLIENT_ID"],
    "InvitationsEnabled": false
  }
}
```

This example leaves `ConnectionStrings:Identity` unchanged. The development appsettings already points to Windows-authenticated LocalDB. If a user secret or environment variable overrides that connection, update or remove the override to use LocalDB. The LocalDB owner account does not verify restricted runtime permissions.

For a separate SQL Server connection, such as the restricted `identity_api_local` login created earlier, store the complete connection string in user secrets:

```powershell
dotnet user-secrets set 'ConnectionStrings:Identity' (Read-Host -MaskInput 'Full API SQL connection string') --project .\src\Identity.Api\Identity.Api.csproj
```

For the Compose SQL Server accessed from a Windows-hosted API, that connection has this shape:

```text
Server=127.0.0.1,14333;Database=Identity;User ID=identity_api_local;Password=<api-password>;Encrypt=True;TrustServerCertificate=True
```

For either database option, set the Auth0 secret and start the API:

```powershell
dotnet user-secrets set 'Iam:Auth0ClientSecret' (Read-Host -MaskInput 'Auth0 Management client secret') --project .\src\Identity.Api\Identity.Api.csproj
dotnet run --project .\src\Identity.Api\Identity.Api.csproj --launch-profile https
```

Outside Development, require verified SQL TLS and a separate management listener. For example, configure `Health__ManagementPort=8081` and `ASPNETCORE_URLS=http://+:8080;http://+:8081` **behind a controlled TLS-terminating edge**. Restrict port 8081 to platform probes, configure only the actual trusted proxy networks, and do not expose it to clients. A management port alone is not authentication. `/health` readiness and `/alive` liveness are available only there; application routes are unavailable there. The [Azure workload example](infra/azure/api-workload.bicep) has not been verified live.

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
2. Give separate API and worker managed identities access only to this secret. Use [keyvault-runtime-access.bicep](infra/azure/keyvault-runtime-access.bicep) as a reviewed starting point; provision the value separately.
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

`Worker:AcceptanceUri` must be a controlled HTTPS URL without credentials, query, or fragment. See [web setup](web/README.md) for the SPA's acceptance route. The email places the invitation token in the URL **fragment**, not a query string.

Your frontend must securely read the fragment, remove it from browser history, authenticate the invited user through Auth0, and send the token in the JSON body of `POST /v1/invitations/accept` with that user's access token. The provider-verified email must match the invitation; accepting an administrator invitation also requires MFA when enforcement is enabled. Do not put invitation links/tokens in logs, analytics, query strings, or referrers. Creation responses never return the secret.

## Calling the API

### Authentication and headers

All `/v1` routes require HTTPS and a valid end-user bearer token. Tenant routes additionally require `X-Tenant-Id`; the header selects a tenant and does **not** grant access.

| Header | When to supply it |
|---|---|
| `Authorization: Bearer <access-token>` | Every `/v1` request |
| `X-Tenant-Id: <organization-id>` | Tenant-scoped operations |
| `Idempotency-Key` | Onboarding, organization creation, and invitation creation; reuse the original key and request on retries |
| `If-Match: "<version>"` | Versioned mutations; use the strong ETag from a read or previous response |
| `X-Correlation-Id` | Optional non-sensitive correlation identifier, at most 64 characters |
| `Content-Type: application/json` | Requests with JSON bodies |

List endpoints use `pageSize` (1-100) and opaque `cursor` values. Pass a returned `nextCursor` unchanged; do not construct or decode your own cursor. Inspect `/openapi/v1.json` in Development for exact schemas, response statuses, and header requirements.

### 1. Onboard the authenticated user

Obtain an access token through your frontend's interactive Auth0 login with verified email and, when enforcement is enabled, MFA. Enter it without putting it in command history:

```powershell
$baseUri = 'https://localhost:7225'
$accessToken = Read-Host -MaskInput 'End-user Auth0 access token'
$headers = @{ Authorization = "Bearer $accessToken" }
$createHeaders = $headers.Clone()
$createHeaders['Idempotency-Key'] = 'first-organization-setup'
$created = Invoke-RestMethod -Method Post -Uri "$baseUri/v1/onboarding/organizations" -Headers $createHeaders -ContentType 'application/json' -Body '{"organizationName":"Example organization"}'
```

The response includes `userId`, `organizationId`, and `membershipId`. Onboarding creates the user, trusted external-identity mapping, organization, owner membership, audit, and idempotency result atomically. The same key and request replay the result; changing the request with that key conflicts. A registered user creates further organizations through `POST /v1/organizations`, not repeated onboarding with a new key.

### 2. Discover and select a tenant

```powershell
$me = Invoke-RestMethod -Uri "$baseUri/v1/me" -Headers $headers
$organizations = Invoke-RestMethod -Uri "$baseUri/v1/me/organizations?pageSize=20" -Headers $headers
$tenantHeaders = $headers.Clone()
$tenantHeaders['X-Tenant-Id'] = [string]$created.organizationId
$organizationUri = "$baseUri/v1/organizations/$($created.organizationId)"
$organizationResponse = Invoke-WebRequest -Uri $organizationUri -Headers $tenantHeaders
```

Discovery and onboarding are pre-tenant exceptions; they do not authorize access to other tenants. Current user status, organization status, membership, permission, and required MFA are checked server-side.

### 3. Update using the current ETag

```powershell
$updateHeaders = $tenantHeaders.Clone()
$updateHeaders['If-Match'] = $organizationResponse.Headers['ETag'] -join ''
$updated = Invoke-RestMethod -Method Patch -Uri $organizationUri -Headers $updateHeaders -ContentType 'application/json' -Body '{"name":"Renamed organization"}'
```

A stale version returns `412`; a missing required precondition returns `428`. Read current state before retrying a versioned mutation, especially after an uncertain network failure. Archiving blocks tenant access but preserves ownership, memberships, and audit. Tenant-user updates change only the selected tenant's display name, not the global Auth0 profile.

### 4. Create an invitation

After enabling invitations and verifying worker access:

```powershell
$roles = Invoke-RestMethod -Uri "$baseUri/v1/roles" -Headers $tenantHeaders
$role = $roles | Where-Object { $_.code -eq 'User' }
$invitationHeaders = $tenantHeaders.Clone()
$invitationHeaders['Idempotency-Key'] = 'invite-example-user'
$body = @{ email = 'invited-user@example.com'; roleId = $role.id; expiresAt = [DateTimeOffset]::UtcNow.AddDays(1).ToString('O') } | ConvertTo-Json
$invitation = Invoke-RestMethod -Method Post -Uri "$baseUri/v1/invitations" -Headers $invitationHeaders -ContentType 'application/json' -Body $body
```

Expiry must be in the future and no more than seven days away. Invitations cannot assign `Owner`, and grants cannot exceed the actor's current permissions. Creation returns metadata, not the secret. The worker emails the acceptance link; acceptance requires a matching provider-verified identity. Use the returned/current ETag when revoking an invitation.

### Endpoint overview

| Area | Routes |
|---|---|
| Onboarding | `POST /v1/onboarding/organizations` |
| Current user | `GET /v1/me`, `GET /v1/me/organizations` |
| Organizations | `POST /v1/organizations`; `GET/PATCH /v1/organizations/{organizationId}`; `POST .../{organizationId}/archive`; `POST .../{organizationId}/ownership-transfers` |
| Catalog | `GET /v1/roles`, `GET /v1/permissions` |
| Users | `GET /v1/users`; `GET/PATCH /v1/users/{userId}` |
| Memberships | `GET /v1/memberships`; `PATCH/DELETE /v1/memberships/{membershipId}` |
| Invitations | `GET/POST /v1/invitations`; `POST /v1/invitations/{invitationId}/revoke`; `POST /v1/invitations/accept` |
| Audit | `GET /v1/audit-records` |

Membership removal requires `user.delete`; other membership administration uses `membership.write`. The owner cannot be removed or assigned through ordinary role editing. Only the current owner may transfer ownership to an eligible active member. Removing a membership cannot leave a registered user with no membership.

## Configuration reference

The API and worker are separate hosts: configure each independently. Feature flags default to `false`; MFA enforcement defaults to `true` except in the checked-in Development configuration. An idle worker logs a warning when no processing is enabled.

| Setting | Purpose |
|---|---|
| `ConnectionStrings:Identity` | The host's restricted SQL connection |
| `Iam:Enabled` | Enables authenticated `/v1` features |
| `Iam:Issuer`, `Iam:Audience` | Exact trusted Auth0 issuer and API Identifier |
| `Iam:Auth0ClientId`, `Iam:Auth0ClientSecret` | Server-only Management API profile-read credentials |
| `Iam:TenantMfaRequired` | Enforces MFA for protected actions; defaults to `true`, but is `false` in local Development |
| `Iam:TenantMfaClaimNamespace`, `Iam:TenantMfaAllowedClients` | Action namespace and allowed end-user Client IDs |
| `Iam:InvitationsEnabled` | Enables invitation routes and services |
| `Iam:KeyVaultUri`, `Iam:KeyVaultInvitationKeySecretName` | Invitation key location |
| `Iam:KeyVaultManagedIdentityClientId` | Optional user-assigned Key Vault identity; omitted means system-assigned |
| `Health:ManagementPort` | Required outside Development when IAM is enabled; configure its listener and network isolation separately |
| `Worker:InvitationDeliveryEnabled` | Enables the invitation delivery processor |
| `Worker:KeyVaultUri`, `Worker:InvitationKeySecretName` | Same invitation key location as the API |
| `Worker:KeyVaultManagedIdentityClientId` | Optional worker-specific user-assigned Key Vault identity |
| `Worker:AcceptanceUri` | Trusted HTTPS frontend acceptance URL |
| `Worker:SendGridApiKey`, `Worker:SendGridSenderEmail` | Restricted sending credentials and verified sender |
| `Worker:InvitationMaxAttempts` | Delivery retry limit, default 5; range 1-100 |
| `Worker:MaintenanceEnabled` | Expire pending invitations and clean expired idempotency records; does not delete audit |
| `Worker:MonitoringEnabled` | Monitor queue health, audit storage, and append-only trigger metadata |
| `Worker:MonitoringIntervalSeconds` | Default 60; range 5-3600 |
| `Worker:OldestDueWarningSeconds` | Default 300; range 1-604800; failed deliveries also warn |

Use double underscores in environment variables, for example `Iam__Enabled=true`, `ConnectionStrings__Identity`, and `Iam__TenantMfaAllowedClients__0`. Do not store passwords, provider secrets, or invitation keys in committed JSON, Compose files, scripts, telemetry, or container images.

### Browser CORS and trusted proxies

- `Iam:CorsOrigins` accepts at most 32 **exact HTTPS origins**, without paths, trailing slashes, wildcards, credentials, query, or fragment. Example: `["https://console.example.com"]`. It applies only to `/v1`, allows GET/POST/PATCH/DELETE and documented headers, exposes ETag/Location/Retry-After/X-Correlation-Id, and does not enable credentialed cookies. CORS is not authorization.
- `Iam:TrustedProxyNetworks` accepts only the controlled edge's CIDRs; `/0` is prohibited. Forwarded headers are ignored by default. Configure proxies to overwrite untrusted incoming headers and supply symmetric `X-Forwarded-For` and `X-Forwarded-Proto` chains; forwarded host headers are not trusted. Restrict direct access to the backend.
- `Iam:ForwardLimit` defaults to 1 and permits 1-5 hops. Do not broaden trust merely to make a test request work.
- Onboarding and mutation rate limits are per API instance, partitioned by source and authenticated subject. `Iam:AnonymousPermitLimit` and `Iam:AuthenticatedPermitLimit` default to 10 and 20 requests/minute. Separate `Iam:MutationAnonymousPermitLimit` and `Iam:MutationAuthenticatedPermitLimit` have the same defaults. Each accepts 1-10000. Add a shared edge limiter for deployment-wide limits.

### Optional Auth0 log ingestion

Use a separate Auth0 Management API client with only `read:logs`, plus a distinct `ProviderLogRuntime` database identity. Configure:

```text
Worker:ProviderLogsEnabled = true
Worker:Auth0Issuer = https://your-tenant.us.auth0.com/
Worker:Auth0ClientId = <log-reader-client-id>
Worker:Auth0ClientSecret = <securely-supplied-secret>
Worker:Auth0InitialLogId = <known-starting-log-id>
ConnectionStrings:IdentityProviderLogs = <restricted-provider-log-connection>
```

`Identity` and `IdentityProviderLogs` must target the same SQL server/database with distinct explicit identities and verified TLS outside Development. On Azure, attach both identities to the single worker and select the provider identity in its SQL connection. Both credentials remain in one process; database role separation is not process isolation.

Polling starts **after** the initial log ID unless a checkpoint already exists. `Worker:ProviderLogPollSeconds` defaults to 15 (5-3600), `Worker:ProviderLogAgeWarningSeconds` to 300 (1-604800), and `Worker:ProviderLogCheckpointAgeWarningSeconds` to 600 (1-604800). Set checkpoint-age thresholds above the polling interval. `Worker:MonitorProviderCheckpoints=true` additionally requires `Worker:MonitoringEnabled=true`.

Pages, receipts, checkpoint changes, and applicable audit are atomic. URLs are restricted to the configured Auth0 HTTPS log endpoint with only one `from` and one numeric `take` parameter; filtered or malformed checkpoints fail closed. Event age is only a lag indicator, not proof of completeness. Checkpoint age cannot detect a stopped worker by itself. Monitor failed and missing successful polls, and reconcile outages within Auth0's finite retention. Receipts currently have no cleanup policy. Real-provider pagination and retention still require verification.

## Testing

Build first, then run the suites individually. Integration tests require a running Docker daemon and apply the migration to disposable SQL Server containers; they do not target your configured application database.

```powershell
dotnet build .\Identity.sln
dotnet test .\tests\Identity.UnitTests\Identity.UnitTests.csproj --no-build
dotnet test .\tests\Identity.IntegrationTests\Identity.IntegrationTests.csproj --no-build
node --test .\infra\auth0\step-up-evidence.test.js
```

The Action test command requires Node.js; CI uses Node 22. Additional checks use the built Debug worker and restored EF tooling:

```powershell
& .\infra\solution-rename.test.ps1
& .\infra\compose-scope.test.ps1
& .\infra\operational-monitor-worker.test.ps1
& .\infra\operational-cleanup-worker.test.ps1
& .\infra\single-worker.test.ps1
```

The worker checks create and clean up their own disposable containers and validate failure isolation, recovery, and restricted database identities. [CI](.github/workflows/ci.yml) also builds Release artifacts, validates Bicep templates, and builds/scans container images. Successful local checks are not evidence that GitHub CI, Azure SQL, real providers, or production image scans have passed.

To test the migration image against a disposable SQL Server, build it and run:

```powershell
docker build --file .\infra\Dockerfile.migrate --tag identity-ci:migrate .
& .\infra\migration-image.test.ps1 -Image identity-ci:migrate
```

The image contains an EF Core migration bundle rather than the SDK; it uses the same migration environment variables and validates them at startup. The test verifies migration application, repeat execution, and connection validation.

## Operations and deployment

### Azure infrastructure

The reviewed starting points under [infra/azure](infra/azure) are **examples, not a complete or verified deployment**:

| Template | Scope |
|---|---|
| `foundation.bicep` | Private Entra-only Azure SQL, vault, registry, internal Container Apps environment, telemetry, and separate runtime identities |
| `keyvault-runtime-access.bicep` | Secret-scoped API and worker access to an existing vault secret |
| `migration-job.bicep` | Manual migration job with its own identity and connection secret |
| `api-workload.bicep` | API workload and separate management listener |
| `delivery-workload.bicep` | One worker co-hosting enabled background services |
| `security-failure-alert.bicep` | Example response-failure alert against an existing workspace and action group |

Provision existing subnets/private DNS, database users and role memberships, secret values, image access, the TLS edge, backups, and alert destinations separately. Principal IDs are used for role assignments; Client IDs select user-assigned identities. Review obsolete grants, egress, regional availability, cost, and effective permissions. Serialize migration executions and restrict migration-job permissions. Compile/template-shape checks do not verify Azure identity, networking, permissions, or probe isolation.

All three runtime images update their OS packages during the build. Rebuild regularly with fresh base images and without cached package-update layers (for example, `docker build --pull --no-cache` with the appropriate Dockerfile), then scan and review the resulting image before deploying its digest. Previously built images are not patched automatically.

### Monitoring, audit, and retries

- Monitor queue age, failed deliveries, email-provider failures, individual failed checks, missing worker activity, database health, and Auth0 log availability. Monitoring checks are independent but run sequentially, so timeouts can delay subsequent checks. Tune thresholds to the workload and test actual alert delivery.
- The API emits fixed `IDENTITY_SECURITY_FAILURE` markers for `/v1` authentication failures, forbidden responses, and intentional tenant-inaccessible 404s. Ordinary 404s and rate-limited 429s are not counted; these are API response signals, not Auth0 login events. Do not enable request scopes or attach identity/request data through other logging providers.
- The alert example starts at 20 matching responses in five minutes with one-minute evaluation. It expects resource-specific `ContainerAppConsoleLogs`, the configured environment/app, and an existing action group. Verify fresh log ingestion before deployment; missing logs cannot trigger a count alert. Monitor alert and ingestion health separately.
- Audit is append-only for runtime identities and must be retained. The trigger metadata check does not prove historical integrity, privileged-activity coverage, or recoverability. Establish retention and recovery objectives, independently audit privileged access, and perform a documented restore test including encryption keys.
- Invitation hashes validate acceptance; encrypted delivery material is removed after successful send or expiry. Keep required historical encryption keys until recovery and retention needs are satisfied. Maintenance does not delete audit records. Idempotency records expire after 24 hours but remain reserved until cleanup removes them.
- EF automatic SQL retries are **not enabled**. Any future retry must repeat the whole transaction with a fresh context and reacquired authorization/locks, not individual commands. An uncertain commit must be reconciled using the original idempotency key or a current-state read. Never automatically repeat external email or Key Vault operations as part of a SQL retry.
- Auth0 profile and log adapters have separate bounded token caches; a 401 invalidates the relevant token for the next request without replaying the failed request. Provider requests refuse redirects. Sensitive provider requests and `/v1` server requests are excluded from existing OpenTelemetry tracing; other instrumentation must preserve redaction.

### Controlled operator procedures

There is no runtime platform-recovery HTTP surface. Use individually attributable, MFA-protected, approved, time-limited database access with an explicit reason and independent database auditing. Do not use shared operator accounts or runtime credentials. Operator privileges can permit direct changes outside application audit; restrict, monitor, and promptly revoke them.

**Invitation replay:**

1. Investigate and resolve the delivery failure; verify tenant, active organization, pending invitation, and unexpired encrypted material.
2. Call `dbo.usp_ReplayFailedInvitationDelivery` with parameterized `@OrganizationId`, `@ResourceId`, `@Kind`, and `@Reason`. The resource is **`OutboxSecrets.MessageId`**, not the invitation ID. Kind must be `invitation`; reason must be non-sensitive, nonempty, and at most 1,000 characters.
3. Check the returned bit and commit any enclosing transaction even when it is `false`, so the request audit is retained. An exception rolls back and does not establish success; record and investigate it independently.
4. Verify committed audit and eventual outcome, record the result, and revoke access. Replay schedules work; it does not prove delivery.

**Provider-log reconciliation/replay:** use `dbo.usp_ReconcileProviderReceipts` with issuer, a `dbo.ProviderEventIds` table-valued parameter of 1-100 distinct IDs, and reason. It returns audited counts; a match does not prove completeness. For replay, pause pollers, verify retention, and select a known receipt preceding the interval. Call `dbo.usp_ReplayProviderLogs` with issuer, receipt ID, expected checkpoint version, and reason. Verify the committed checkpoint, restart polling, and reconcile; receipts and last successful commit time are preserved. A known anchor may still be too late, and expired provider logs cannot be recovered. Runtime roles are not granted either procedure. Protect provider identifiers and SQL parameters from logging.

These procedures require target-environment provisioning and rehearsal. Preserve any existing audit archive until a separately approved replacement demonstrates equivalent retention, integrity, access, and recovery.

### Release checklist

Before protecting real data, verify:

- Tenant isolation and the role matrix, including MFA and delegated permissions.
- Ownership, last-membership, invitation, and audit invariants under concurrency and restricted SQL identities.
- Live Auth0 verified-email/MFA behavior, SendGrid delivery, Key Vault rotation, and real-provider log pagination.
- Azure SQL semantics, private networking, TLS, effective permissions, and isolated health probes.
- Backup restoration, required keys, audit retention, operator procedures, and end-to-end alerts.
- Controlled migrations, deployable images, image scans, and actual CI results.

See [ARCHITECTURE.md](ARCHITECTURE.md) for the full scope, deferred capabilities, and release gates.

## Contributing

### Project map

| Location | Responsibility |
|---|---|
| `src\Identity.Api\Features` | Feature endpoints and response mapping |
| `src\Identity.Contracts\V1` | Versioned HTTP request and response contracts |
| `src\Identity.Application\Features` | Use cases, provider-neutral ports, and results |
| `src\Identity.Domain` | Pure membership/ownership rules and fixed permission catalog |
| `src\Identity.Infrastructure\Persistence` | Feature stores/readers, EF entities/configuration, and SQL safeguards |
| `src\Identity.Infrastructure\Security`, `src\Identity.Infrastructure\Email` | Key Vault encryption and SendGrid adapters |
| `src\Identity.Auth0` | Auth0-specific identity, MFA evidence, and log adapters |
| `src\Identity.Worker` | Background-service host |
| `src\Identity.ServiceDefaults`, `src\Identity.AppHost` | Shared hosting/telemetry and local orchestration |
| `tests\Identity.UnitTests`, `tests\Identity.IntegrationTests` | Feature tests, HTTP/SQL tests, and composition checks |

Features are organized within architectural boundaries. Endpoints call services or readers directly; there is **no mediator**. Larger features use meaningful use-case subfolders, not mandatory commands/queries/services layers. Shared types stay at the narrowest scope that needs them; use one type per matching file and folder-aligned namespaces.

For example, invitation creation runs from `src\Identity.Api\Features\Invitations\Create` through `src\Identity.Application\Features\Invitations\Create` to `src\Identity.Infrastructure\Persistence\Invitations\Create`, with wire contracts in `src\Identity.Contracts\V1\Invitations`.

### Adding an operation

1. Add the endpoint and versioned HTTP contract under the corresponding feature.
2. Add application orchestration and ports; keep domain invariants independent of persistence.
3. Implement the persistence port. Preserve transactional authorization rechecks, locks, expected versions, idempotency, and atomic audit. An earlier HTTP authorization check is not a substitute.
4. Register application services in `IamHosting`, persistence ports in `DatabasePersistenceRegistration`, and routes in `Program.cs`. Apply the required flags, authentication, tenant permissions, MFA, rate limits, and request limits.
5. Document real response schemas/statuses and applicable header/pagination requirements using `Produces`, `ProducesProblem`, and the existing OpenAPI metadata helpers. Metadata does not enforce behavior.
6. Add focused unit and HTTP/SQL integration tests, including authorization and failure paths; update generated-document contract tests and relevant documentation.

Persistence entities are separate from domain models and HTTP contracts. Application tables/columns use PascalCase; SQL procedures use `usp_`, triggers `TR_`, and constraints/indexes the existing `PK_`, `AK_`, `FK_`, `IX_`, `CK_`, and `DF_` conventions. EF migration files retain their generated partial-type conventions. After deployment, use compatible reviewed migrations; do not replace the applied baseline or discard retained audit.

### XML documentation and formatting

`Directory.Build.props` generates an XML documentation file for **every project** and treats missing public/protected documentation and malformed or mismatched documentation tags as build errors. Document public/protected types and members, including constructors, interfaces, enum values, constants, delegates, events, and operators. Document important internal types and their public, protected, and internal members too; CS1591 does not enforce internal documentation.

Use meaningful summaries and applicable `param`, `typeparam`, `returns`, and `exception` tags. Use `inheritdoc` when an implementation shares its interface/base contract. Document positional record and primary-constructor parameters on the type declaration. Generated source does not require hand-maintained comments. The root `.editorconfig` defines formatting preferences; formatting is not currently enforced by CI.

## Troubleshooting

| Symptom | Check |
|---|---|
| `/v1` routes return 404 | Enable `Iam:Enabled`; invitation routes additionally require `Iam:InvitationsEnabled`. Restart after configuration changes. |
| Startup rejects configuration | Replace placeholders, supply required secrets/SQL connection, and check issuer trailing slash, MFA client array, and production management port. |
| 400 HTTPS required | Use the HTTPS development profile or a correctly configured trusted TLS edge; do not spoof forwarded headers. |
| 401 | Use an unexpired RS256 **access token** for the exact configured issuer/audience, not an ID token or Management API token. |
| 403 / MFA required | Check the allowed human client and, when MFA enforcement is enabled, trusted Action-issued evidence; sign in interactively with supported MFA. |
| Tenant operation returns 404 | Verify selected organization, active user/organization/membership, and resource scope; intentional non-disclosure may hide an inaccessible tenant. |
| SQL login or certificate failure | Check migrations, the host's own runtime identity/role, host-vs-container server name, TLS, and certificate trust. Never disable verification in production. |
| 412 / 428 | Read the current strong ETag and supply `If-Match`; do not blindly retry a stale mutation. |
| 429 | Respect `Retry-After` and review per-instance and edge quotas. |
| 503 during onboarding/acceptance | Check Auth0 Management client permission/connectivity and verified email without logging provider response bodies. |
| 503 or retrying invitation delivery | Check vault identity, secret version/format, networking, verified SendGrid sender, restricted API key, and worker logs. Desktop `az login` does not satisfy managed identity. |
| No invitation email | Ensure worker processing is enabled and its SQL connection is configured; investigate due work, retries, and failed deliveries. A SendGrid 202 is not delivery confirmation. |
| SQL integration tests cannot start | Ensure Docker's Linux-container daemon is running and the pinned SQL Server image can be pulled. |

Report issues with sanitized reproduction steps and configuration **key names**, never tokens, invitation links, credentials, private connection strings, or personal data.
