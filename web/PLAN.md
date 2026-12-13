# Identity web MVP plan

This plan is the agreed scope. Changes to the scope require approval before implementation.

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

The API is the authority for identity verification, tenant access, permissions, and
the configured MFA policy. MFA is optional for test-only MVP development; the
release gate for real users and data remains in place. An invitation creates membership only when it is accepted. Invitation secrets
must not enter logs, query strings, analytics, or referrers.

## Out of scope

Billing, dashboards, custom roles, platform administration, and other features not
listed above. The existing API and infrastructure remain the source of truth for
release readiness.
