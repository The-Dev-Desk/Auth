# Using the API

## Calling the API

### Authentication and headers

All `/v1` routes require HTTPS and a valid end-user bearer token. Tenant routes additionally require `X-Tenant-Id`; the header selects a tenant and does **not** grant access.
Bearer authentication also checks the current local account status: a linked
disabled account is rejected even when its token has not expired. A provider
identity not yet linked to an account may still access onboarding.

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
| Current user | `GET /v1/me`, `GET /v1/me/organizations`, `GET /v1/me/archived-organizations`, optional `DELETE /v1/me` |
| Organizations | `POST /v1/organizations`; `GET/PATCH /v1/organizations/{organizationId}`; `POST .../{organizationId}/archive`; `POST .../{organizationId}/restore`; `POST .../{organizationId}/ownership-transfers` |
| Catalog | `GET /v1/roles`, `GET /v1/permissions` |
| Users | `GET /v1/users`; `GET/PATCH /v1/users/{userId}` |
| Memberships | `GET /v1/memberships`; `PATCH/DELETE /v1/memberships/{membershipId}` |
| Invitations | `GET/POST /v1/invitations`; `POST /v1/invitations/{invitationId}/revoke`; `POST /v1/invitations/accept` |
| Audit | `GET /v1/audit-records` |

Membership removal requires `user.delete`; other membership administration uses `membership.write`. The owner cannot be removed or assigned through ordinary role editing. Only the current owner may transfer ownership to an eligible active member. Removing the final membership leaves the account and external identity intact.

`DELETE /v1/me` is available only in explicitly enabled, enrolled Development deployments. `GET /v1/capabilities` reports `accountDeletion: true` only while a matching retry worker is active. Recent strong MFA is required; ownership of any active or archived organization produces `409`. A durable request returns `202` with `{"status":"pending"}`. A lost guard or retry worker produces `503`. The worker deletes linked identities in its configured Auth0 tenant; use a dedicated test tenant and test accounts only. See [operations](operations.md#opt-in-local-development-deletion-and-purge) for configuration and recovery limitations.

Only the current Owner with `organization.write` can archive an organization. Archiving retains members and data but blocks tenant access. The Owner can find archived organizations using the paginated current-user endpoint and restore them with `If-Match` set to the listed version; restore does not use `X-Tenant-Id` and follows the configured tenant MFA policy. Both actions are audited.

Automatic organization deletion is disabled by default. When an explicitly enabled local-development worker is active, organizations with a recorded archive date become eligible for deletion after 30 days; older archives without a recorded date are retained. The `organizationDeletion` capability indicates whether a matching worker holds its lease, not a guaranteed deletion deadline. The lifecycle policy and its limitations are documented in [operations](operations.md#organization-and-identity-lifecycle-policy).
