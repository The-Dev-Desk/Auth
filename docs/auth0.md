# Auth0 setup

## Auth0 setup

### 1. Register the API and end-user application

1. In the Auth0 Dashboard, create an **API** with a stable Identifier, such as `https://identity-api.example.com`, and **RS256** signing. The Identifier becomes `Iam:Audience`; it is not necessarily the API's listening URL. Keep an existing Identifier unchanged unless its consumers and provider configuration are migrated together.
2. Create a **Single Page Application** or the appropriate native/web application for your frontend. Configure its exact allowed callback URLs, logout URLs, and web origins. These belong to your frontend, not the Identity API.
3. Use an Auth0 client SDK and **Universal Login** with the authorization code flow and PKCE for public clients. Request an access token for the API Identifier. Use the **access token**, not an ID token, when calling Identity.
4. Enable email verification in your identity connection and verify the user's email before onboarding or invitation acceptance. The backend retrieves the trusted profile from Auth0; client-submitted email or verification flags are not accepted.

If you configure a hosted-login logo, use a publicly reachable HTTPS image.
Open the login and signup pages in a browser and confirm the logo loads; an
expired or missing image URL can leave both pages without branding.

The issuer is the exact HTTPS origin ending in `/`, for example `https://your-tenant.us.auth0.com/`. If using a custom domain, verify that token issuer, discovery, audience, and Management API access are consistent. Do not assume similar-looking issuers are interchangeable.

#### Optional custom domain

An Auth0 custom domain, such as `login.example.com`, changes the address of
Auth0's hosted login pages; it does not require deploying a separate login
server. Configure it under **Branding > Custom Domains** in Auth0, add the DNS
records Auth0 provides, and complete its verification. Auth0 can manage the
TLS certificate. Follow the [custom domain instructions](https://auth0.com/docs/customize/custom-domains)
for the selected certificate option.

Auth0 currently includes one custom domain on the Free plan, subject to credit
card verification; the domain name itself may have registration or DNS costs.
Plans and limits can change, so check [Auth0 pricing](https://auth0.com/pricing)
and your tenant's eligibility before making changes.

To use the custom domain, configure `VITE_AUTH0_DOMAIN` with the hostname and
the API's `Iam:Issuer` with the matching HTTPS issuer ending in `/`. Set
`Iam:Auth0ManagementIssuer` to the canonical Auth0 tenant HTTPS origin ending
in `/`, such as `https://your-tenant.us.auth0.com/`. The API uses that origin
for the Management API audience while making token and API requests through
the configured `Iam:Issuer` domain. Keep the
API Identifier (`Iam:Audience` and `VITE_AUTH0_AUDIENCE`) unchanged unless
separately migrating it. When provider log ingestion is enabled, set
`Worker:Auth0Issuer` to the custom issuer and
`Worker:Auth0ManagementIssuer` to the canonical tenant origin. If a management
issuer is omitted, the API or worker uses its configured issuer, preserving
the existing behavior for deployments without a custom domain.
Rebuild and deploy the hosted SPA when its Vite
configuration changes, and update and restart or redeploy affected server
hosts. Verify discovery, token issuer and audience, Management API access,
sign-in, onboarding and invitations in the target environment. See Auth0's
[custom domain API guidance](https://auth0.com/docs/customize/custom-domains/configure-features-to-use-custom-domains#apis).

The domain, SPA client ID and API Identifier are public configuration: Vite
embeds them in the browser bundle. Do not put Management API secrets or other
credentials in `VITE_` variables or source control.

#### Shared local and development tenant

When local and hosted development share a tenant, separate these resources:

| Resource | Local | Hosted development |
|---|---|---|
| SPA | Local SPA application | Hosted development SPA application |
| API / audience | Local API Identifier | Hosted development API Identifier |
| Database connection | Local database connection | Hosted development database connection |
| Profile-read client | Local machine-to-machine application | Hosted development machine-to-machine application |

Auth0 connection names cannot be renamed. Replacing a connection creates new
Auth0 subjects: existing SQL identities and organization memberships do not
transfer, and an existing normalized email can block onboarding. Before any
future connection replacement, plan SQL identity reconciliation or an
authorized reset of the affected data.

Each SPA is authorized only for its own API and connection. Keep its API's
audience and allowed human client list aligned, and restart local hosts after
changing configuration. The two connections separate accounts, not the tenant:
Management API permissions such as `read:users` apply tenant-wide. Separate
credentials limit credential sharing but do not enforce a connection-level
security boundary. Use separate Auth0 tenants where strong isolation is needed.
Auth0 tenant settings and email configuration remain shared.
Auth0 API Identifiers cannot be renamed; use display names to label existing
APIs without changing their identifiers.

**Existing identities require a migration plan.** This application keys local
external identities by the exact issuer and subject, and also uses the issuer
for idempotency and provider-log state. Switching the login domain changes the
token issuer; changing configuration alone can prevent existing users from
being recognized. The application does not provide an automatic issuer
migration. Plan and test identity, operational-state, rollback and
reconciliation handling before switching an existing environment; do not
assume the old and new issuer are interchangeable. Users may need to sign in
again.

#### Password confirmation

Auth0's standard Universal Login signup does not include a confirm-password
field. Auth0 describes adding one with a [Universal Login partial](https://support.auth0.com/center/s/article/Confirm-re-type-password-field-on-sign-up)
or Advanced Customizations. Partials require a custom domain and page template;
signup customization is plan-dependent, so check current Auth0 pricing and
tenant eligibility. A custom domain alone does not enable the feature. If
implemented, compare passwords in the browser without submitting or storing
the confirmation value, and test the hosted signup flow.

### 2. Create a server-side Management API client

Create a separate **Machine to Machine application**, authorize it for the **Auth0 Management API**, and grant only `read:users` for profile lookup. Store its Client ID in `Iam:Auth0ClientId` and its Client Secret in a secure configuration source. These are **not** your frontend application's credentials, and its secret must never be shipped to a browser.

A machine-to-machine token is used internally for profile lookup; it is not a substitute for the human bearer token required by administrative workflows.

#### Optional verification-email resend

Resend is disabled by default. Before enabling `Iam:VerificationEmailResendEnabled`,
deliberately review whether to grant the server-side Management API client
`update:users` in addition to `read:users`. **`update:users` is a powerful
user-update grant**, not a resend-only permission; assess its least-privilege
impact, protect the client secret, restrict access and monitor use. Missing
scope or provider configuration causes requests to fail rather than report
success. Do not grant the scope to the SPA.

Configure and enable the Auth0 verification email template, provider and
verification redirect for your environment. Point the redirect to the public
HTTPS SPA's `/email-verification` page. Successful verification returns to the
app; users without an available session are asked to sign in. Failed or
ambiguous results offer a path back to the app. Ensure each environment's
verification redirect leads to the intended SPA and database. The
SPA and API do not treat the redirect as proof that an identity is verified.
When environments share an Auth0 tenant, use separate SPA applications and
configure the verification template's Redirect To field to select a fixed URL
for each application. Auth0's redirect customization is plan- and tenant-dependent.
For resend, set `Iam:Auth0VerificationEmailClientId` on each API to its own
SPA's client ID; this is distinct from the Management API client ID. If omitted,
Auth0 chooses the default application, which may redirect to a different
environment. Restart the API after changing this setting. A localhost redirect
works only on the computer running the local SPA.
The
[Auth0 verification job endpoint](https://auth0.com/docs/api/management/v2/jobs/post-verification-email)
returns 201 when a job is created; neither that response nor this API's 202
confirms email delivery. The endpoint accepts no target identity: it uses the
validated bearer token's issuer and subject. The shared SQL database permits
one request per identity and at most 100 requests in total per fixed ten-minute
window, even across API replicas. Up to two requests per identity and 200 total
can occur close to a window boundary. Reservations are made before contacting
Auth0, so failed or uncertain provider requests also consume the budget. A full
global budget blocks all identities, including new ones, until the next window.
All replicas must share the same database;
the existing worker cleanup removes expired quota records. Database failure
blocks resend. Enabling the flag or changing Auth0 grants is a separate operator
action, not performed by this application.

### 3. Configure the MFA policy

The local Development configuration sets `Iam:TenantMfaRequired` to `false` for test-only MVP development. This allows allowed end-user clients to perform administrative actions without MFA; a stolen password can therefore be sufficient to compromise an organization. Use test accounts and data only. **MFA remains a release gate for real users and data.** The API logs a warning when enforcement is disabled.

Outside that Development configuration, enforcement defaults to `true`. `Iam:TenantMfaClaimNamespace` and `Iam:TenantMfaAllowedClients` remain required in either mode: the latter restricts protected actions to allowed, non-delegated human clients. Disabling MFA does not disable bearer validation, verified-email checks, or tenant authorization. When enforcement is enabled, configure Auth0 as follows:

1. Configure Auth0's hosted MFA policy to require MFA for administrators and users exercising delegated administrative permissions. Verify supported OTP or WebAuthn enrollment and login behavior with your tenant's plan and settings.
2. Create a **Post Login Action** using [step-up-evidence.js](../infra/auth0/step-up-evidence.js).
3. Add these Action secrets:

   | Action secret | Value |
   |---|---|
   | `STEP_UP_AUDIENCE` | The exact API Identifier used by `Iam:Audience` |
   | `STEP_UP_NAMESPACE` | A canonical HTTPS namespace ending in `/`, such as `https://claims.example.com/auth/` |
   | `STEP_UP_CLIENT_IDS` | Comma-separated end-user application Client IDs allowed to receive MFA evidence |
   | `STEP_UP_LOCAL_AUDIENCE` | Optional second API Identifier, for example `https://local-api.example.com/` |
   | `STEP_UP_LOCAL_CLIENT_IDS` | Required with `STEP_UP_LOCAL_AUDIENCE`; comma-separated clients for that audience |

4. Deploy the Action and attach it to the **Login flow**. Configure the same namespace and Client IDs in `Iam:TenantMfaClaimNamespace` and `Iam:TenantMfaAllowedClients`.
5. Sign in interactively with MFA and verify the access token contains the Action's namespaced `mfa_at` and `mfa_factor` claims. Do not copy tokens into public JWT inspection sites or logs.

The optional local settings must be provided together. The Action emits evidence
only for a matching audience/client pair; the original settings continue to
work without the local pair. Verify both environments after deploying changes.

The Action records provider-issued evidence; **it does not itself enable or enforce MFA**. When enforcement is enabled, administrative access, organization creation, and administrator invitation acceptance require supported evidence no older than 12 hours. Refresh-token exchanges do not receive these Action claims; reauthenticate interactively when needed. Missing, stale, future, duplicated, or unsupported evidence fails closed. Verify the actual tenant behavior before release.

References: [Auth0 API registration](https://auth0.com/docs/get-started/apis), [authorization code with PKCE](https://auth0.com/docs/get-started/authentication-and-authorization-flow/authorization-code-flow-with-pkce/call-your-api-using-the-authorization-code-flow-with-pkce), [Management API access tokens](https://auth0.com/docs/secure/tokens/access-tokens/management-api-access-tokens), and [MFA](https://auth0.com/docs/secure/multi-factor-authentication).
