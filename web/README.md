# Identity web

The earlier MVP scope and stack are in [PLAN.md](PLAN.md); the
[account and organization portal plan](../ORGANIZATION-PORTAL-PLAN.md) records
the later implementation and remaining release checks. This is a pre-release
React SPA; it is not ready to protect real users or data. The API remains the
authority for authentication evidence, permissions, and tenant isolation.

## Branding

The SPA uses an indigo, slate, and sky-blue brand palette. The reusable
desk-shaped SVG marks are in [public/brand](public/brand): `mark.svg` is for
light backgrounds and `mark-dark.svg` is for dark backgrounds. The SPA itself
currently uses the light theme. This branding does not change Auth0's hosted
login or SendGrid emails.

To replace the branding:

1. Update the name, mark URL, and palette in [`src/brand.ts`](src/brand.ts).
2. Replace the SVG images in [public/brand](public/brand), or add your own
   images there and update the mark URL. Remove unused original marks if you
   do not want them included in your build.
3. Update the fallback title and favicon in [`index.html`](index.html). The
   running app sets these from `brand.ts`, but the fallback appears before
   JavaScript starts or if it fails.
4. Configure your own logo and colors in Auth0 Universal Login. Update the
   invitation and verification templates and their hosted images separately in SendGrid.
   Use assets you are authorized to distribute and accessible HTTPS URLs for
   provider-hosted pages and email.
5. Run the [checks](#checks) and verify the sign-in page, app header, browser
   title, favicon, and both email template previews.

## Local setup

Prerequisites: Node.js 26 and npm, the Identity API running at
`https://localhost:7225`, and the API's SQL and Auth0 configuration described
in the [local development guide](../docs/identity/local-development.md) and
[Auth0 guide](../docs/identity/auth0.md). IAM routes are disabled until the
API is configured. Trust the .NET development HTTPS certificate locally
(`dotnet dev-certs https --trust`).

1. In your own Auth0 tenant, create a **Single Page Application** for this
   frontend. Set Allowed Callback URLs, Allowed Logout
   URLs, and Allowed Web Origins to `http://localhost:5173`. Enable the
   appropriate database connection and Universal Login sign-up.
2. Copy `.env.example` to `.env.local` and fill in your Auth0 domain, local SPA client
   ID, and local Identity API Identifier (audience). For a shared development
   tenant, see the [environment mapping](../docs/identity/auth0.md#shared-local-and-development-tenant).
   These values are public client
   configuration, not secrets. Never put a client secret or Management API
   credential in any `VITE_` variable.
3. Configure the API's issuer and audience to match the tenant and API
   Identifier. Add the SPA client ID to the API's allowed MFA clients. For
   test-only local MVP development, MFA enforcement is disabled; verified email
   remains required. See the [Auth0 guide](../docs/identity/auth0.md#3-configure-the-mfa-policy) for the security risk and the
   MFA release gate. The SPA does not itself enforce or manufacture MFA evidence.
4. From `web`, run `npm ci`, then `npm run dev`. Open
   `http://localhost:5173`.

Vite proxies `/v1` to the HTTPS API, so the browser uses the same local origin.
The proxy verifies the API certificate; if Node does not use the Windows trust
store, set `NODE_USE_SYSTEM_CA=1` in the shell before starting Vite. Do not
disable certificate verification. The local HTTP address is for loopback
development only. Deployments need HTTPS, an SPA fallback for deep links, and
a same-origin `/v1` reverse proxy; the Vite development proxy is not a
production server.

New users must verify their Auth0 email before registering a local account,
creating their first organization, or accepting an invitation. An explicitly
unverified new user sees **Verify your email**, with an option to sign up with a
different address. Resend is offered only when managed verification is enabled
in the SPA and API; otherwise check spam or contact support for help. Signing up
with a different address signs out first; it does not delete the original
account. The logout redirect uses the configured SPA
origin with a `signup=restart` query parameter to resume signup. For owner
onboarding, a successful verification link returns to the app without requiring
the original tab. If no session is available, the user signs in before
continuing. The API checks the provider's current verified
email when registration, onboarding, or invitation acceptance is submitted; neither the
redirect nor the SPA's email claim grants access.

Sign-in and onboarding transitions use a branded, header-free loading screen
with a message appropriate to the current step. Email verification itself
remains an instruction screen while the user checks their inbox.

With [managed verification](../docs/identity/auth0.md#optional-managed-verification-handoff)
enabled in both SPA and API, signup and invitation verification request the
first email automatically and offer resend through SendGrid. A request accepted
by the provider does not confirm delivery. Requests are limited per identity
and by a shared SQL budget across API replicas. The SPA checks the authenticated
API capability before sending; if the capability cannot be checked, retry or
contact support. A localhost link works only on the computer running the
local SPA. A failed or ambiguous result offers a path back to the app rather
than claiming success.

In the default Auth0-managed flow, invitations are kept in the original tab's session storage. If verification
opens in that tab, the app resumes the invitation. If it opens
in another tab, return to the invitation tab and select **I’ve verified my
email**, or reopen the invitation email. The verification redirect cannot
reliably identify an invitation in another tab or device; it does not exchange
cross-tab notifications or invitation secrets. **Sign in with another account**
on the invitation page preserves the invitation while switching accounts.
After a successful acceptance, the app opens the invited organization.
The optional managed verification flow
can carry the invitation securely to the verification window, prefill sign-in,
and switch an unrelated signed-in account. It requires coordinated API, SPA,
Auth0, and SendGrid setup and is disabled by default.
For a valid invitation, the API can check the configured Auth0 database
connection and direct a recipient to sign-in or signup with the email prefilled.
If account detection is disabled, unavailable, or inconclusive, the SPA offers
both choices. The email in `login_hint` is visible in the Auth0 authorization
request and must not be logged by intermediaries. Hosted contextual messages are deferred; an optional Universal Login
customization is described in the [Auth0 guide](../docs/identity/auth0.md).

When a validated invitation names a different account from the signed-in user,
the SPA offers an account switch. If selected, it starts Auth0 logout, retains
the invitation in that tab, and signals
other app tabs on the same origin, browser profile and browsing mode. Those tabs
end their local UI session and require interactive sign-in. This signal contains
no invitation secret or email; suspended tabs notice it when they resume.
Auth0 logout can affect other applications sharing its SSO session and does not
instantly revoke already-issued access tokens. If browser storage is unavailable,
the SPA reports the limitation. When preparation fails, an unauthenticated user
gets a choice; an authenticated user must retry preparation before acceptance.

## Invitations

Invitation creation requires `Iam:InvitationsEnabled` and the configured
worker, SendGrid and Key Vault described in the [invitations guide](../docs/identity/invitations.md).
The invitation and member-role forms offer only non-Owner roles whose permissions
the current user can delegate; the API rechecks authorization when submitting.
Point `Worker:AcceptanceUri` to the HTTPS SPA's `/invitations/accept` route;
the SPA must use the same API and database where the invitation was created.
The SPA removes the secret from the
URL immediately, retains it in tab-scoped session storage across Auth0
redirects, and clears it after acceptance or sign-out. No analytics or
third-party scripts should be added to the acceptance page.
The invited user must sign in or register with the address that received the
invitation. After verification, the user confirms acceptance; the API checks
the invitation secret and current verified provider email before granting
membership. If acceptance fails, the invitation is retained for recovery.

The marketing site can link to `/create-organization` on the SPA origin. The
route continues through Universal Login and uses the existing onboarding or
organization-creation API according to whether the account is registered.
The Organizations chooser and switcher offer creation shortcuts to registered
users, including members and users with no active organization. The marketing
site is a public entry point, not an authorization boundary. A role in an
existing organization does not control creation of an independent organization.

The invitation form uses the authenticated `/v1/capabilities` response to
check whether invitation routes are enabled. Deploy or restart the updated API
before the updated SPA; an older API cannot answer that check, so the SPA
shows an availability error instead of offering a form that may not work.
This capability reports route configuration, not guaranteed email delivery.

## Organization administration

After registration, a user with no active organizations sees an empty state and
can create one; archived-owner recovery remains available. A sole active
organization opens directly, while multiple organizations use a searchable,
paged chooser. Invitations and authorized deep links take precedence. The
chooser separates **Open** from permission-gated **Manage**; the switcher and
collapsible navigation provide access between organizations and administration.
The account menu provides sign-out and global account settings. Display-name
editing is optional and available only when enabled by the API; it stores a
user-controlled value in Auth0, not the application database. See the
[Auth0 setup](../docs/identity/auth0.md) before enabling it.

The organization page shows actions according to the current role's permissions.
On the **Members** tab, authorized users can edit roles or remove eligible
members from their table rows. The **Invitations** tab contains pending invitations,
history, and available resend and revoke actions. **Settings** contains renaming,
ownership transfer, and archival; **Activity** contains audit records. Ownership
transfer opens a dialog to select a member, provide a reason, and confirm.
Invitations can be filtered by email and history status; activity can be filtered
by event type and an inclusive range of local calendar dates. Both lists are
filtered by the API before pagination, and changing a filter returns to the
first page. Deploy or restart the updated API before using these filters: older
API versions may ignore them.
Organization, member, and ownership-candidate searches update after typing pauses;
each new search starts on the first page. Ownership candidates are selected from
the search suggestions. Recent search and membership results are cached in memory
for 15 seconds and invalidated after changes; the API still checks eligibility.
When the API supplies `Retry-After` with a rate-limit response, the client displays
the wait and avoids early requests sharing the affected API policy. Invitation-specific
resend cooldowns remain separate. Search retries are
explicit; mutations are never replayed automatically. Limits remain enforced by
the API, and missing retry timing is reported without assuming a wait duration.
Member details stack on narrow screens, and activity entries show a readable
event name alongside the original event code and identifiers.
Only the current Owner can transfer
ownership, archive an organization, or restore it from the organization list.
Archiving disables member access but retains the organization and its data.
Automatic deletion is disabled by default; when the guarded local-development
worker is active, organizations with a recorded archive date become eligible
for permanent deletion after 30 days. Older archives without a recorded archive
date are retained. The SPA checks the API capability before describing its status.

Account deletion is offered only when the API reports that its guarded
local-development workflow is available. The confirmation explains that the
user must transfer ownership first. An accepted request blocks access and
can continue processing after sign-out; it does not guarantee provider-wide
session revocation. The API remains authoritative for permissions and
concurrency checks.

The API prevents removing the organization Owner. Removing a membership,
including a user's last one, does not delete the user's account or their
memberships in other organizations. If a change is
rejected because its version is stale, refresh and review it before retrying.

### Local HTTPS for invitation testing

The worker requires an HTTPS acceptance URL. To test on the same computer,
register `https://localhost:5174` as an allowed callback URL, logout URL, and
web origin in the Auth0 SPA, preserving existing entries. Export the trusted
.NET development certificate to a private, user-only directory outside the
repository. The exported key is unencrypted, so restrict directory permissions
and remove the files when no longer needed:

```powershell
dotnet dev-certs https --trust
$certDir = Join-Path $env:LOCALAPPDATA 'Identity\https'
New-Item -ItemType Directory -Force $certDir | Out-Null
dotnet dev-certs https --export-path "$certDir\localhost.pem" --format PEM --no-password
$env:LOCAL_HTTPS_CERT_PATH = "$certDir\localhost.pem"
$env:LOCAL_HTTPS_KEY_PATH = "$certDir\localhost.key"
$env:NODE_USE_SYSTEM_CA = '1'
npm run dev -- --port 5174
```

Run the last four commands in the same terminal from `web`. Stop an existing
Vite server first, or, when intentionally running both, pass `--bypass-lock`
after `--port 5174`. Use `https://localhost:5174/invitations/accept` as the
local worker's acceptance URI. This loopback URL only works in a browser on the
same computer and must not be used for invitations to other devices.

For hosted development, [Dockerfile](Dockerfile) builds the SPA with the three
public `VITE_AUTH0_*` build arguments and serves it on port 8080. Rebuild the
image when these values change. Set the optional
`VITE_MANAGED_VERIFICATION_ENABLED=true` build argument only when the API's
managed verification flow is also configured and enabled. Set `API_UPSTREAM` to the
internal API's hostname, with a port if needed and no scheme; the server proxies
`/v1/` over HTTPS with certificate and hostname validation. It trusts the system
CA bundle by default. For a private development CA, mount its public certificate
and set `API_UPSTREAM_CA_FILE` to that file; never disable verification or mount
the API's private key in the web container. Coordinate certificate rotation so
the trusted bundle includes both old and new certificates during the change.
Place the web app behind an HTTPS-terminating
ingress and configure Auth0 for the resulting SPA origin. The container does
not expose an API or provide HTTPS by itself. Use test data only.
By default the proxy overwrites `X-Forwarded-For` with its immediate client's
address. When the API is behind Azure Container Apps HTTP ingress, set
`API_FORWARDED_FOR_HEADER` to the two-character value `""` (as Terraform
does). Nginx then omits the header, allowing Container Apps to add its own
single forwarded address. Otherwise Container Apps appends another address,
which is incompatible with the API's symmetric forwarded-header requirement.
The API consequently sees the web app's address, not the browser's, for
source-based rate limiting. This does not establish a trusted proxy boundary:
verify the immediate proxy and restrict environment routing before enabling IAM.
When the API terminates TLS itself behind internal TCP ingress, it can leave
forwarded-header processing disabled instead. In that case the API uses the
connection's source address, not the browser address, for rate limiting.
Each deployment must supply its own Auth0 values. GitHub Actions can provide
these public values as environment variables at build time; they are embedded
in the browser bundle and are not secrets. Keep server credentials in a secret
manager, not in frontend build arguments or source control. CI tests with
example values; the development release uses separately configured public
environment variables. See [deployment automation](../docs/identity/operations.md#deployment-automation).

Organization setup uses a server-persisted attempt associated with the signed-in
provider identity. For 30 days, returning on another tab or device offers the
same unfinished setup or the organization created by a lost response. Review a
completed setup before starting another, or discard an unfinished one. The
server fences late requests after closure; it does not deduplicate separate
direct API requests that bypass the attempt protocol. After 30 days, check active
and archived organizations before starting again. Do not assume a network
error means creation failed. Deploy the updated API before the SPA.

## Checks

Run `npm run test`, `npm run lint`, and `npm run build`. The build requires the
three public Auth0 values from `.env.local` or the build environment. These
checks do not verify the live Auth0 configuration, MFA, email delivery, or the
end-to-end API workflow.
