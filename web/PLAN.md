# Identity web MVP plan

This records the earlier agreed MVP scope. The later
[account and organization portal plan](../ORGANIZATION-PORTAL-PLAN.md)
supersedes conflicting onboarding, navigation, and role assumptions and
records the implemented work and remaining release checks.

## Stack

- React and TypeScript, built with Vite
- Material UI for accessible, familiar components
- React Router for navigation and the Auth0 React SDK for hosted authentication
- Feature-first application code, with a shared API client
- Focused automated tests and setup instructions

## Delivery

1. Establish the project, development configuration, and Auth0 SPA integration.
2. Provide sign-up/sign-in, first-organization onboarding, organization discovery,
   additional organization creation, and organization selection.
3. Show organization members and let authorized users invite people; support
   accepting an emailed invitation for both new and existing identities.
4. Verify the workflows and document local setup and remaining provider limitations.
5. Add authorized organization and member administration, invitation management,
   and audit viewing for existing API capabilities. Membership removal continues
   to honor the API's owner protection.
6. Allow an Owner to archive an organization and restore it from their organization
   list. Retain its data until the deletion safeguards are ready.
7. Add development-only account deletion and automatic organization deletion
   after the 30-day recovery period, with audit preservation, access blocking,
   and a local test journal. Do not enable either deletion workflow until its
   recovery and retry safeguards are in place. Provider-wide Auth0 session
   revocation and production-grade deletion safeguards remain release concerns.
8. Improve organization and member discovery with server-side alphabetical search
   and paging, prominent create/invite actions, and a copyable organization ID.
   Archived organizations are also loaded one page at a time. If abbreviated IDs
   collide on the visible page, show the full IDs.
   Show pending invitations by default, retain history, and let authorized
   administrators resend an unexpired invitation with a replacement link.
   Add automated accessibility checks alongside manual accessibility testing.

## Approved onboarding refinements

- Owners verify their email before organization setup, with managed resend
  when enabled and different-email recovery.
- Invitees should go directly to the appropriate hosted sign-in or signup,
  with the invited email prefilled and contextual guidance. If account
  detection is unavailable, offer both choices. After verification, the user
  reviews and accepts the invitation before opening the organization.
- Switching to the invited or verified account should notify other app tabs in
  the same browser profile and browsing mode without transferring invitation
  secrets.

Explicit acceptance, the invited-organization destination, connection-scoped
account detection, invitation email prefill, and invitation account switching
are implemented. An opt-in managed verification flow carries encrypted
handoff context and checks provider verification before continuing or switching
accounts. Hosted-login contextual messages remain deferred. The managed flow
requires coordinated configuration and complete end-to-end testing in each
target environment before release; the original Auth0-managed flow retains its
tab-local limitations.

The API is the authority for identity verification, tenant access, permissions, and
the configured MFA policy. MFA is optional for test-only MVP development; the
release gate for real users and data remains in place. An invitation creates membership only when it is accepted. Invitation secrets
must not enter logs, query strings, analytics, or referrers.

## Out of scope

Billing, dashboards, custom roles, platform administration, and other features not
listed above. The existing API and infrastructure remain the source of truth for
release readiness.
