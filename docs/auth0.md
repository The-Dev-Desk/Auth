# Auth0 setup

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

4. Deploy the Action and attach it to the **Login flow**. Configure the same namespace and Client IDs in `Iam:TenantMfaClaimNamespace` and `Iam:TenantMfaAllowedClients`.
5. Sign in interactively with MFA and verify the access token contains the Action's namespaced `mfa_at` and `mfa_factor` claims. Do not copy tokens into public JWT inspection sites or logs.

The Action records provider-issued evidence; **it does not itself enable or enforce MFA**. When enforcement is enabled, administrative access, organization creation, and administrator invitation acceptance require supported evidence no older than 12 hours. Refresh-token exchanges do not receive these Action claims; reauthenticate interactively when needed. Missing, stale, future, duplicated, or unsupported evidence fails closed. Verify the actual tenant behavior before release.

References: [Auth0 API registration](https://auth0.com/docs/get-started/apis), [authorization code with PKCE](https://auth0.com/docs/get-started/authentication-and-authorization-flow/authorization-code-flow-with-pkce/call-your-api-using-the-authorization-code-flow-with-pkce), [Management API access tokens](https://auth0.com/docs/secure/tokens/access-tokens/management-api-access-tokens), and [MFA](https://auth0.com/docs/secure/multi-factor-authentication).
