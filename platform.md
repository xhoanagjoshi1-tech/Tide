# Tide accounts, plans, billing, and administration

## Product boundary

Tide has two parts:

- **Local app:** captures and stores screen text, search index, entities, summaries, and time data on the user's device.
- **Cloud control plane:** stores account identity, verified email state, plan/subscription state, device licenses, and payment-provider identifiers.

Screen captures and the personal archive do not go to the cloud. The account service must not expose archive content to Tide administrators. Optional encrypted sync would be a separate product decision and is not part of this plan.

## Reference model from Goldfish

Goldfish's public product describes a personal on-device memory and offers account settings, plan state, subscription management, deletion controls, capture pause, and app/domain exclusions. Its public site currently says the product is free during beta; its docs list Free, Goldfish Pro, and Founding Member. Public sources do not describe a Business workspace or shared archive. Tide should follow its local-first privacy boundary and define Business as team billing and license management, with separate personal archives by default.

Sources: [Goldfish FAQ](https://goldfish.sh/faq), [Goldfish settings](https://docs.goldfish.sh/reference/settings/), [Goldfish homepage](https://goldfish.sh/).

## Plans

The four requested names are Free, Personal, Professional, and Business. Monthly and annual billing are required for paid plans. Exact prices and feature limits remain product decisions; do not encode guessed numbers in the app.

| Plan | Suggested scope | Billing owner |
|---|---|---|
| Free | Local archive, basic search, one user | Individual |
| Personal | Full personal memory features | Individual |
| Professional | Higher limits and advanced workflows/MCP | Individual |
| Business | Team seats, centralized billing, organization administration; each user's archive remains private | Organization |

Implement entitlements as server-owned feature flags and limits, not scattered plan-name checks. Store monthly/annual prices as provider price IDs in configuration.

## User flows

1. User creates an account with email and password.
2. Tide sends a short-lived, single-use email verification link. Until verified, paid checkout and device activation remain unavailable.
3. User sees plan cards and a monthly/annual switch on the website. Free can be selected without payment.
4. Paid plans open Paddle-hosted checkout. Tide never receives or stores card details.
5. Paddle sends signed webhook events. Tide verifies signatures, stores idempotently by event ID, then updates subscription and entitlements.
6. The account page shows current plan, renewal/cancellation state, licensed devices, and a link to Paddle's customer portal for payment methods, invoices, and cancellation.
7. Tide Desktop signs in, registers a device, and receives a short-lived license token. It refreshes entitlement periodically and has a defined offline grace period.

Paddle's subscription guidance recommends persisting subscription state locally and updating it from `subscription.created` and `subscription.updated` webhooks. Its hosted customer portal covers payment history, invoices, payment methods, and subscription changes. Sources: [webhook events](https://developer.paddle.com/webhooks/), [provisioning access](https://developer.paddle.com/build/subscriptions/provision-access-webhooks/), [customer portal](https://developer.paddle.com/concepts/sell/customer-portal/).

## Interfaces

### Customer UI

- Public home and pricing pages with monthly/annual selection.
- Sign up, sign in, verify email, resend verification, and reset password.
- Account overview with plan, subscription state, next renewal, and device list.
- Manage billing button that opens a short-lived Paddle portal session.
- Device revoke action and account/data deletion flow.
- In Tide Desktop: sign-in, license state, plan details, and account link. Personal archive actions remain local.

### Admin UI

- Separate `/admin` area; no registration can grant admin role.
- Search accounts and inspect verification, plan, subscription, device count, and webhook/payment event IDs.
- Suspend/reactivate accounts, revoke device licenses, and record support actions in an audit log.
- View email delivery state and resend verification/reset messages.
- No screen text, snapshots, entities, or personal archive contents.
- Require MFA for staff and role-based access; log all sensitive actions.

## Services and data

- ASP.NET Core account/licensing API and Blazor Web App for customer/admin UI.
- PostgreSQL for accounts, organizations, memberships, subscriptions, entitlements, device registrations, webhook inbox, and audit events.
- Paddle Billing for hosted checkout, subscriptions, and customer portal, subject to seller onboarding approval for the Albanian business.
- Transactional email provider for verification, password reset, and essential service notices. Payment receipts and invoice delivery can remain with Paddle.
- Secrets such as Paddle API keys and webhook signing secrets live only in the server's secret store, never in Tide Desktop or the repository.

Stripe's current supported-country list does not include Albania, so it is not the default choice for an Albanian merchant without another eligible business entity. Paddle's seller exclusions do not list Albania, but Tide must complete Paddle's onboarding and obtain approval before relying on it. Sources: [Stripe availability](https://stripe.com/global?frame=0), [Paddle supported sellers](https://www.paddle.com/help/start/intro-to-paddle/which-countries-are-supported-by-paddle).

## Delivery phases

1. Define feature entitlements and price IDs for the four plans; confirm whether Business has seat minimums and who can manage seats.
2. Build account, email verification, customer UI, and admin UI against a development database and sandbox mail provider.
3. Add Paddle sandbox checkout, signed/idempotent webhook ingestion, subscription state, and customer-portal links.
4. Add desktop sign-in, device registration, entitlement checks, and offline grace policy without syncing memory content.
5. Run end-to-end tests in Paddle sandbox, configure production email/domain/secrets, complete Paddle seller onboarding, then enable live billing.

## Implementation status in this repository

- `src/Tide.Cloud` is an ASP.NET Core account portal with confirmed-email registration, sign-in, verification, and password reset pages. After registering, the page waits and continues by itself once the link in the email is opened, on any device.
- "Continue with Google" appears when `Google__ClientId` and `Google__ClientSecret` are set. The redirect address to register in Google Cloud is `https://<domain>/signin-google`. Tide asks Google only for `openid` and `email`. An address that someone registered without confirming passes to the person who proves it through Google, and the earlier password stops working. An existing confirmed account is joined only for Gmail and Workspace addresses; others sign in with their password.
- `/Connect` links Tide on a computer to the account. `POST /api/connect` exchanges a one-time code for the key of that computer, and the portal keeps only the hash of the key. `POST /api/usage` receives, for each day, minutes and searches, plus the version. The person can disconnect a computer under `/Account`.
- The user portal has Free/Personal/Professional/Business cards, a monthly/annual switch, account/subscription/device views, and Paddle customer-portal handoff.
- Paddle checkout startup creates a short-lived, user-bound checkout attempt. The webhook endpoint verifies `Paddle-Signature`, deduplicates `event_id`, and updates cached subscription/plan state.
- `/Admin` is the founders' dashboard: new and active users for each day or week, and for each user the email, sign-in method, registration, last sign-in, last activity, active days, hours, searches, version and platform. It opens for confirmed accounts listed in `Founders__Emails` (separated by commas) and for the `Admin` role. Bootstrap an admin using `BootstrapAdmin__Email` and `BootstrapAdmin__Password` server environment variables. No admin role can be assigned through registration.
- Development uses SQLite and console email links. SMTP can be configured through `Mail__Smtp__*`. Production database hosting/provider, email sender domain, deployment secrets, and Paddle seller account are not set up.
- Paddle client/API/webhook keys and product price IDs are intentionally blank until the business account and plan prices exist. Paid checkout remains disabled without them.
- The desktop app signs in through the portal when it has its address (`TidePortal` in `backend/Tide.csproj`, empty for now, or `TIDE_PORTAL`). It does not enforce plan entitlements yet.
- `Portal__Address` is the public `https` address when a tunnel or another server on the same computer answers for the portal. Every other way in is sent there, so links in emails cannot point elsewhere. `X-Forwarded-For` and `X-Forwarded-Proto` are believed only from the same computer.
- `Portal__Folder` holds the settings with the secrets, the database, the data-protection keys and the daily backups. [The README](README.md#run-the-portal-on-this-computer) explains the files and how to go back to a backup. Outside Windows the keys are not encrypted, so only the portal's own user may read that folder.
- One internet address can post 10 sign-in or registration attempts a minute and cause 20 emails an hour, and one person gets at most one reset or confirmation email a minute.
- Before strangers use the portal it still needs: a second factor for founders; deleting an account; backups on another disk; and a full privacy policy. `/Privacy` lists truthfully what is stored, but it is not a legal text.

Run the development portal with `dotnet run --project src/Tide.Cloud`. In Development, verification and reset links are written to the application log. Configure the founders, the bootstrap admin and all keys only through local user-secrets or environment variables, never in `appsettings.json`.

## Decisions still needed

- Prices for each paid plan and annual discount.
- Feature and limit matrix, including device counts, AI usage, and retention policy.
- Business seat rules, minimum seats, and whether organization admins can only manage licenses or also invite/remove members.
- Email provider and sender domain.
- Offline grace duration and behavior when a subscription expires.
