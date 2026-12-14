# Operations and deployment

## Operations and deployment

The [Terraform configuration](../infra/terraform/README.md) defines the proposed
Azure resources but has not been verified live. Do not apply it or import existing
resources until its deployment behavior and plan have been reviewed.

### Azure infrastructure

Provision existing subnets/private DNS, database users and role memberships, secret values, image access, backups, and alert destinations separately. Principal IDs are used for role assignments; Client IDs select user-assigned identities. Review obsolete grants, egress, regional availability, cost, and effective permissions. Serialize migration executions and restrict migration-job permissions. Mock-plan checks do not verify Azure identity, networking, permissions, or probe isolation.

The API, web, worker, and migration images update their OS packages during the build. Rebuild all images regularly with fresh base images and without cached package-update layers (for example, `docker build --pull --no-cache` with the appropriate Dockerfile), then scan and review each resulting image before deploying its digest. Previously built images are not patched automatically.

### Deployment automation

The public repository's CI builds and tests the API and SPA, validates
Terraform, and scans images. The development worker deployment in
`.github/workflows/ci.yml` is pending its first end-to-end verification. After
all CI jobs pass on a push to `main`, it builds and scans the worker again,
publishes it to GHCR, and deploys the resulting digest. It does not deploy the
API, web app, production, or infrastructure, and never applies Terraform.

The `development-worker` GitHub environment must allow deployments only from
protected `main`. Configure its non-secret `AZURE_CLIENT_ID`,
`AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `WORKER_RESOURCE_GROUP`, and
`WORKER_NAME` variables. Its Azure federated identity must trust only that
repository and environment; the assigned role needs Container App read/write
and revision read/deactivate, scoped to the development worker. Container App
write permits more than an image change, so protect workflow and environment
changes. Ensure the private GHCR `identity-worker` package grants this
repository's Actions token write access, and the worker's existing registry
credential can pull it. A package's Actions access is separate from linking it
to a repository. Verify these permissions and the first run; do not assume they
work merely because the workflow exists.

Deployment refuses an active worker, command overrides, or any of the four
processing flags not explicitly set to `false`. It checks that `main` has not
advanced before deployment, waits up to 10 minutes for the new revision to
become ready, and attempts to deactivate every revision afterward, including
on an update failure. An already configured image is not restarted. A new push
can still occur during an in-progress deployment. Check the Actions result and inspect revisions after any failure or
cancellation: runner termination, Azure errors, or asynchronous updates can
prevent cleanup, so a stopped state is not guaranteed. Never enable invitation
delivery as part of this automation; an enabled worker may send pending mail.
Starting and testing delivery requires separate operational approval.

Production deployment still requires reviewed code, immutable image digests,
least-privilege short-lived credentials, protected state, a reviewed saved plan,
and a separately verified private-network runner and image publication path.
Never run untrusted public pull requests on a privileged self-hosted runner.

### Credential rotation and expiry

Maintain an environment-specific inventory for each credential in use. Record
its purpose, owner, where it is managed, expiry status, next review or
rotation, affected services, and verification and rollback results. Keep actual
expiry and rotation dates in private operations records, not this public guide.
Never record credential values, private keys, or key IDs in the inventory. A
rotation date is not necessarily a provider-enforced expiry. Reconcile the
inventory with each environment; the list below is not proof that every live
credential has been found.

| Credential or key | Expiry to check | Rotation and verification |
|---|---|---|
| Internal API TLS certificate and private key | Certificates have an expiry; development renewal is manual and untested. | Monitor expiry, update web trust before changing the API certificate, verify TLS and rollback, then retire old trust. |
| Public web and other external TLS certificates | Certificates have an expiry; current dates and renewal ownership are **unknown**. | Identify provider-managed and custom certificates, monitor renewal, and verify browser and service TLS after renewal. |
| Auth0 token-signing keys and certificates | Check provider certificate expiry and the active/next key status. | Test rotation in development; verify JWKS refresh and validation of still-valid tokens before retiring an old key. |
| Auth0 Management API application credentials | Provider settings may include credential expiry; current dates are **unknown**. Check profile lookup and provider-log clients separately where used. | Replace the affected client credential, update its consumers securely, verify the integration, then revoke the old credential. |
| SendGrid API keys | Check the provider and any secret-store expiry metadata; current expiry dates are **unknown**. Inventory invitation delivery and Auth0 email credentials separately if both are configured. | Replace each key with appropriately restricted access, update its consumers, and verify the corresponding email flow before revoking the old key. |
| Registry pull credentials | GitHub tokens can have an expiry; the credential currently used by Container Apps has an **unknown** expiry. | Replace and update affected registry references; verify image pulls before revoking the old credential. |
| Invitation encryption key | Key Vault secret expiry is optional; the current value is **unknown**. An expiry attribute does not by itself guarantee that retrieval is blocked. | Rotate with a new version while retaining old versions needed for queued invitations and backups. Test delivery and recovery before retiring historical keys. |
| SQL passwords or other database credentials | Check expiry wherever password authentication is used; local and migration credentials may differ. Azure development uses Entra-only SQL authentication. | Rotate each applicable credential and verify the affected connection and permissions. Do not introduce passwords where managed identity is used. |
| Other provider, deployment, backup, or recovery credentials | Check each configured service for expiry; inventory and dates are **not yet verified**. | Assign an owner and review date, document the affected systems, and rehearse replacement and recovery. |

Also track expiration and renewal ownership for any domains used by the
application, Auth0, and email. Domain registration dates are **not verified**.

The GitHub-to-Azure deployment identity uses OIDC rather than a stored client
secret. Managed identities and short-lived access tokens do not require manual
rotation of a stored client secret, but their trust and permissions still need
review. A SendGrid template ID is configuration, not a credential.

The Key Vault invitation-key expiry could not be checked with the current
operator's permissions. An authorized operator must check metadata without
retrieving or copying the secret value. For versioned Container Apps secret
references, update the reference and restart or deploy the affected revision,
then verify it before revoking the old credential; see the
[Terraform guide](../infra/terraform/README.md#azure-terraform). Monitor dates
and establish reminders independently; no expiry monitoring is verified.

### Cost planning

- **Azure:** Container Apps compute and networking, SQL compute and storage,
  private endpoints and DNS, Premium registry, Key Vault operations,
  observability, backups, state/plan storage, a private runner, and data
  transfer can be billable. Development scale-to-zero does not remove all
  network or storage charges; production SQL and registry have paid baselines.
- **Auth0:** review your tenant's plan, active-user allowances, MFA features,
  and any applicable add-ons.
- **SendGrid:** review sending limits, paid email plans, and domain-related
  costs. Acceptance by SendGrid does not guarantee delivery.
- **GitHub:** private-runner infrastructure and GitHub plan features may cost
  extra; environment approval features vary by repository visibility and plan.

Estimate for your actual region and usage, set budget alerts, and monitor
spending. Alerts are not hard spending caps.

For test-only Azure development, an internal TCP ingress can carry TLS directly
to the API, avoiding reliance on forwarded headers. The web proxy must verify
the API certificate and hostname, and the API's management port must not be
exposed through ingress. A private development certificate needs a tested
rotation procedure and expiry monitoring. Internal TCP scaling from zero
requires a TCP scale rule. With no trusted client address, anonymous callers
can share a rate-limit bucket; limits also remain per replica.

Health checks and the invitation worker can keep a serverless SQL database
awake. A free-tier database configured to pause at its allowance limit becomes
unavailable until the allowance resets; scale-to-zero does not guarantee
availability or a fixed Azure bill.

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

For a development-versus-production comparison and trackable tasks, see
[development and production readiness](production-readiness.md).

Before protecting real data, verify:

- Tenant isolation and the role matrix, including MFA and delegated permissions.
- Ownership, last-membership, invitation, and audit invariants under concurrency and restricted SQL identities.
- Live Auth0 verified-email/MFA behavior, SendGrid delivery, Key Vault rotation, and real-provider log pagination.
- Azure SQL semantics, private networking, TLS, effective permissions, and isolated health probes.
- Automated certificate renewal and rotation, and rate limiting that remains effective across clients and replicas.
- Container Apps environment-level HTTP routes do not directly expose the internal API, and route-management permissions are restricted.
- Backup restoration, required keys, audit retention, operator procedures, and end-to-end alerts.
- Controlled migrations, deployable images, image scans, and actual CI results.

See [ARCHITECTURE.md](../ARCHITECTURE.md) for the full scope, deferred capabilities, and release gates.
