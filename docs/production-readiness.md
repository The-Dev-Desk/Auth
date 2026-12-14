# Development and production readiness

This checklist separates the low-cost, **test-only** Azure development setup
from work required before using the product with real users or data. It is not
an approval to release. Check each item against the actual production
environment; a development test or Terraform mock plan is not production
evidence.

The development observations below are a snapshot from **2026-12-14**. Recheck
the live configuration before operating it. Do not copy credentials, tokens,
invitation links, private connection strings, or personal data into this
document or its evidence.

## Development snapshot

- IAM and the invitation API are enabled for testing. MFA enforcement is off;
  use test accounts and data only.
- An existing VNet-integrated Container Apps environment is still in use.
  The current development deployment is **not** a no-VNet deployment. SQL and
  Key Vault use restricted public networking and service endpoints; verify
  effective rules and identities rather than assuming either is private.
- Browser traffic uses HTTPS. The web app verifies TLS to the internal API
  using a development certificate. Rotation is manual and has not been
  rehearsed or automated. Track its expiry in private operations records.
- The API and web apps can scale to zero. SQL uses a free serverless offer
  that can pause when its allowance is exhausted. Cold starts, SQL activity,
  networking, storage, and other resources can still affect availability and
  cost.
- The SendGrid dynamic template and worker template ID are configured, but the
  deployed worker image predates template support. Worker delivery is disabled
  and its revisions are stopped. Invitations can be queued but are not being
  delivered. Deploy the updated worker and verify its configuration before
  enabling delivery; activating an enabled worker can send all pending work.
- Sign-in and organization creation were verified. New-user signup and
  invitation delivery and acceptance have not been verified end to end. Obtain
  separate approval before sending a test invitation.

See the [invitation guide](invitations.md) for development worker operation and
the [operations guide](operations.md) for costs, monitoring, and recovery.
The [Terraform guide](../infra/terraform/README.md) describes a proposed
configuration, not a reconciled inventory of the live environment. Do not
import or apply it without a complete reviewed plan and separate approval.

## Before production

Leave items unchecked until the named control has been implemented and
verified in the target environment. Record the date, owner, result, and a
pointer to protected evidence in the appropriate private operations records.

### Identity and tenant isolation

- [ ] Enable and verify Auth0 MFA and backend MFA enforcement for owners,
  administrators, operators, and users exercising delegated administrative
  permissions. Test missing and stale assurance and account recovery.
- [ ] Verify signup, email verification, sign-in, and invitation acceptance
  with real provider integrations and authorized test accounts. Confirm the
  invited address matches the verified identity.
- [ ] Verify the role matrix and tenant isolation, ownership and last-membership
  rules, invitation authorization, and concurrency behavior using restricted
  identities.

### Networking and traffic protection

- [ ] Establish and test the production ingress and network trust boundaries,
  including private connectivity and DNS for protected services, restricted
  egress, route-management permissions, and isolated health probes. Confirm no
  environment-level HTTP route exposes the API.
- [ ] Use appropriate trusted TLS certificates for browser and service traffic;
  automate expiry monitoring and renewal, and rehearse rotation and rollback.
  Do not rely on the manually rotated development certificate.
- [ ] Implement and test rate limiting that remains effective across clients
  and replicas. The development limits are per replica and anonymous callers
  can share a source bucket.

### Invitations, secrets, and data

- [ ] Deploy the template-capable worker and configure the production sender,
  restricted SendGrid key, active template, acceptance URL, and managed
  invitation key. Test actual delivery, acceptance, retries, expiry, and
  controlled replay; SendGrid acceptance is not proof of delivery.
- [ ] Provide reliable unattended worker operation and alerting. Verify
  recovery after restarts, abandoned leases, queue growth, failed delivery,
  and provider outages; do not rely on manually starting the development
  worker.
- [ ] Verify least-privilege managed identities, SQL runtime and migration
  roles, secret access, and key rotation. Retain historical encryption keys for
  as long as recovery and retention require them.
- [ ] Set backup, recovery, and audit-retention objectives. Test database and
  key restoration, preserve existing audit records, and independently audit
  privileged access.

### Deployment and operations

- [ ] Verify production SQL behavior, migrations, monitoring, alert delivery,
  provider-log availability, and the controlled operator procedures in the
  target environment.
- [ ] Establish reviewed deployment automation, protected state,
  least-privilege credentials, immutable scanned images, rollback procedures,
  and access-controlled deployment approvals. Verify actual CI and deployment
  results.
- [ ] Estimate production costs and set budgets and alerts for compute,
  networking, storage, backups, logs, provider services, and operations.
  Budget alerts are not spending caps.

Use the [architecture](../ARCHITECTURE.md) and
[operations release checklist](operations.md#release-checklist) for the full
security invariants and procedures; this checklist does not replace them.
