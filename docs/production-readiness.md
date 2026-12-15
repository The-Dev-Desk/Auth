# Development and production readiness

This checklist separates **test-only** development choices from work required
before using the product with real users or data. It is not an approval to
release. Check each item against your own environment; a development test or
Terraform mock plan is not production evidence. Keep deployment-specific
inventories, expiry dates, credentials, tokens, invitation links, private
connection strings, and personal data out of this public documentation.

## Development guidance

- IAM and invitation delivery are disabled by default. If MFA enforcement is
  disabled, use test accounts and data only; MFA remains a production gate.
- Verify your own networking, SQL and Key Vault access, TLS trust, and
  certificate expiry. Development certificates and manual renewal are not a
  substitute for tested production certificate management.
- Scale-to-zero and free service allowances can introduce cold starts,
  availability limits, and costs. Verify your actual configuration and budget.
- Configure and verify the invitation worker, sender, and template before
  enabling delivery. Starting an enabled worker can process all pending
  invitations. Test sign-in, signup, delivery, and acceptance in your own
  environment.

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
- [ ] Verify the role matrix and tenant isolation, ownership and membership removal
  rules, invitation authorization, and concurrency behavior using restricted
  identities.

### Networking and traffic protection

- [ ] Establish and test the production ingress and network trust boundaries,
  including private connectivity and DNS for protected services, restricted
  egress, route-management permissions, and isolated health probes. Confirm no
  environment-level HTTP route exposes the API.
- [ ] Use appropriate trusted TLS certificates for browser and service traffic;
  automate expiry monitoring and renewal, and rehearse rotation and rollback.
  Do not rely on manually rotated development certificates.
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
  privileged access. Keep Azure SQL's default 7-day point-in-time recovery for
  now; consider 35 days for production after evaluating recovery needs and
  additional storage costs. This database recovery window is separate from the
  proposed 30-day organization recovery period.
- [ ] Before enabling permanent deletion, approve and implement the
  [organization and identity lifecycle policy](operations.md#organization-and-identity-lifecycle-policy),
  including audit retention, legal holds, Auth0 identity scope, backup handling,
  and access-token invalidation.
- [ ] Deny application access for deleted accounts, including requests using
  already-issued access tokens. Provider-wide session revocation is deferred:
  Auth0's Management API session endpoints require an Enterprise plan.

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
