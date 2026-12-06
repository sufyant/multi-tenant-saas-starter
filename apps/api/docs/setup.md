# Provider setup

What the API needs from the providers it runs on, and how to set them up. The architecture does not depend on these providers (fixed rule 6 of `ARCHITECTURE.md`); the notes for each one are here. `configuration.md` lists the settings, and `local-run.md` runs the API on a local machine.

## 1. Database provider

The API needs PostgreSQL 18 and the two roles of R2 and R7: an owner role for the migrations and an application role for running code. `db/bootstrap.sql` creates both.

- `db/bootstrap.sql` runs before the first migration, against the API's own database. It runs as the owner of that database, and that role needs `CREATEROLE`. A superuser is not needed, but a superuser works too.
- The script is safe to run again. A rerun sets the passwords given and changes nothing else. If either role is a superuser, can bypass RLS, can create databases or can create roles, the script stops and names the role and the attribute.
- `ConnectionStrings:Messaging` is needed when `ConnectionStrings:Database` goes through a pooler in transaction mode. Wolverine's message store holds session-level advisory locks, so the setting then names a direct or session-mode connection of the application role.
- `ConnectionStrings:Migrations` names a direct connection of the owner role. Only the `migrate` command gets it (R3).
- A ControlPlane migration creates the extension `pg_trgm` for the search of the lists (K5 in `api-catalog.md`). It is a trusted extension, so the owner role creates it with the `CREATE` privilege on the database that `db/bootstrap.sql` grants. No other grant is needed. The provider's PostgreSQL must offer the standard extensions (`contrib`); the official image, Railway and Neon do.

### Railway

The deployed API uses Railway's PostgreSQL template, one service per environment. `docs/deployment.md` at the repository root gives the steps and the connection formats.

- The template runs the image `ghcr.io/railwayapp-templates/postgres-ssl:18`, with a volume. It creates the database `railway` and the superuser `postgres`.
- Run `db/bootstrap.sql` as `postgres`, once per environment, with new passwords. The API never connects as `postgres`.
- There is no pooler. `ConnectionStrings:Database` connects directly over the private network, so Wolverine uses it too. Do not set `ConnectionStrings:Messaging`.
- Support scope: Railway's database support covers the template as Railway ships it. A database whose roles are changed through SQL leaves that scope, and `db/bootstrap.sql` creates roles through SQL. From then on, the database is ours to manage. Railway's support still helps with the platform: provisioning, volumes, networking, and the flows for backups and point-in-time recovery. Source: Railway docs, "Databases", "Database support scope".

### Neon (alternative)

Neon works too, because the API uses plain PostgreSQL. It is not the default, because the worker polls its PostgreSQL queue every second (`src/Api/Messaging/MessageStorage.cs`), so a Neon compute never suspends.

- Run `db/bootstrap.sql` as the owner role that Neon created with the project, such as `neondb_owner`.
- Create the application role with this SQL, not in the Neon console. A role that the console creates is a member of `neon_superuser`, which can bypass RLS. R10 then stops the application.
- Give each environment its own Neon project or branch. A Neon branch starts as a copy of its parent, with the parent's data and role passwords. So do not branch staging from a production branch that holds data, and run `db/bootstrap.sql` on the new branch with new passwords.
- Neon's pooled endpoint is a pooler in transaction mode. If `ConnectionStrings:Database` uses it, set `ConnectionStrings:Messaging` to the direct endpoint. `ConnectionStrings:Migrations` uses the direct endpoint too: its host name has no `-pooler`.

## 2. Identity provider

The API needs these from an identity provider:

- OpenID Connect discovery (`/.well-known/openid-configuration`) and its signing keys, served over HTTPS with a certificate the server trusts. The issuer URL is `Host:Authentication:Issuer`.
- Session tokens that carry `sub` (the user) and `sid` (the session). A token without `sid` is refused (API2).
- `fva` in the session token for the second factor: the minutes since the first and the second factor were verified, `-1` for never. The system door requires a verified second factor (A6).
- Invite-only sign-up with email verification. Only an invitation of the identity provider lets a person sign up. The API asks for one when it invites an address that has no account (A7). The person signs up through its link and then accepts our invitation with the invited address verified.
- A Backend API, called only from the API's server. Its URL and secret key are `ControlPlane:Clerk:BackendApiUrl` and `ControlPlane:Clerk:SecretKey`. The API uses six calls and nothing else: let an address sign up, withdraw that permission, read a user's verified email addresses, ask whether an address belongs to another account, replace a user's email address, and delete a user (`IIdentityProvider`, A7).
- No webhooks. Nobody edits a user at the identity provider, so nothing flows back.

On Clerk:

- Use the session token. A JWT template's token carries no `sid`, so the API refuses it.
- Enable the second factor. A root system admin enrolls a device before their first request to `/v1/platform/...`.
- The sign-up mode is Restricted (`.clerk/`, below). Clerk sends no email: the API's invitation email carries Clerk's link.
- Let an address sign up: the API first asks `GET users?email_address=<address>`. An address with an account needs no invitation: Clerk would refuse one, and the person signs in. For any other address the API calls `POST invitations` with `notify` false, `ignore_existing` true, `redirect_url` our accept link with our invitation code, and `expires_in_days` our invitation's lifetime in whole days, rounded up (1 to 365). `ignore_existing` lets two tenants invite the same person, and lets a new invitation replace one whose withdrawal has not run yet. The answer's `url` is the link in our email, and its `id` is kept on our invitation.
- When the person opens the link, Clerk sends them to our accept link and adds `__clerk_ticket`. The web signs them up with the ticket (`signUp.ticket()`), which verifies the invited address. Clerk's own sign-up form shows Google and Microsoft only when the ticket leaves a requirement open; with no password and no names, the ticket alone completes the sign-up. The person then signs in with an email code, Google or Microsoft.
- Withdraw: `POST invitations/{id}/revoke`. An invitation that is no longer pending answers 400, and an unknown one 404; the API takes both as done. Our invitation ends Clerk's when it is revoked, replaced or cancelled, when its tenant closes, and when its lifetime is over; an accepted one needs nothing.
- Read the verified addresses: `GET users/{user id}`; the API reads the addresses whose verification status is `verified`. It reads no name: ControlPlane owns the names (A7). After a Google or Microsoft sign-in, Clerk may keep that provider's names on its side, and the API never reads them.
- Delete a user: `DELETE users/{user id}`, after ControlPlane's deletion commits. A user already gone answers 404, which is done.
- Each call has the time limit `ControlPlane:Clerk:Timeout` and the retries `ControlPlane:IdentityProvider:RetryDelays`.

### Clerk settings as code

The Clerk instance settings are code, as the Railway settings are. One file, `.clerk/config.json` at the repository root, holds the settings of both instances. It holds only the settings below, as a partial instance config (`clerk config schema` lists the keys). It is the one source of the values. Change a setting in the file, in a pull request. The maintainer then applies it to each instance. Nobody changes a setting in the Clerk dashboard, except for the manual steps below.

| Instance | Serves |
| --- | --- |
| development | local and staging |
| production | production. `clerk deploy` creates it (see the manual steps below) |

The two instances do not differ today, so the file has no override for one instance. A change that needs a difference adds the override. Each Clerk application has these two instances. The repository names no application: each maintainer links their own checkout to their own application.

1. `clerk auth login` (or set `CLERK_PLATFORM_API_KEY`).
2. `clerk link`, from the repository root. It asks for the application and stores the link in the CLI's own settings, not in the repository, as `railway link` does. Instead of a link, `CLERK_APP_ID` can name the application, for example in CI.
3. `pnpm clerk:plan` prints, for each instance, the difference between the file and the live instance. It changes nothing. Add `development` or `production` to plan one instance only.
4. `pnpm clerk:apply development` or `pnpm clerk:apply production` prints the same difference for that instance, asks, then applies it. It needs the instance name. Read the plan first.

Without a link and without `CLERK_APP_ID`, the script stops and says so.

The settings. The values are in `.clerk/config.json` only.

| Setting | Key | Why it is set |
| --- | --- | --- |
| Sign-up mode | `auth_access_control.sign_up_mode` | Only an invitation lets a person sign up (A7) |
| Email sign-in and verification | `auth_email.used_for_sign_in`, `auth_email.sign_in_strategies`, `auth_email.verify_at_sign_up`, `auth_email.verification_strategies` | A person signs in with an email code and verifies their address at sign-up. No magic link |
| Password | `auth_password.enabled`, `auth_password.required` | No password: an email code, Google or Microsoft signs a person in |
| Social sign-in | `connection_oauth_google`, `connection_oauth_microsoft` | Google and Microsoft sign a person in. A new person still needs an invitation |
| First and last name | `user_model.first_name`, `user_model.last_name` | Clerk asks for no name. After a Google or Microsoft sign-in it may keep that provider's names on its side (A7). The API keeps the one name it uses (`users.name`) and sends Clerk none |
| Multi-factor | `auth_multi_factor.authenticator_app`, `auth_multi_factor.backup_code` | The system door needs a verified second factor (`fva`). A backup code signs in a person who lost their device |
| Bot protection on sign-up | `auth_attack_protection.bot_protection.captcha_enabled` | Stops automated sign-up attempts |
| User enumeration protection | `auth_attack_protection.enumeration_protection` | Sign-in never tells a visitor whether an address has an account or an invitation |
| Account lockout | `auth_attack_protection.user_lockout.enabled`, `.max_attempts`, `.duration_in_minutes` | 10 failed sign-in attempts in a row lock the account for 60 minutes. Email codes, authenticator codes and backup codes count. A guessed code is the only way in without the person's mailbox, so the number of guesses is limited. Clerk emails the person when it locks the account. A system admin unlocks it earlier in the Clerk dashboard. These are Clerk's defaults, set on purpose so that the plan shows a change (Clerk documentation, "Lock accounts after failed sign-ins"; OWASP Authentication Cheat Sheet, "Account Lockout") |

Secrets are not in the file. The CLI gets its credentials from `clerk auth login` or `CLERK_PLATFORM_API_KEY`; it does not need the instance secret key. The development instance uses Clerk's shared Google and Microsoft credentials. An apply to production reads the OAuth credentials from `CLERK_GOOGLE_CLIENT_ID`, `CLERK_GOOGLE_CLIENT_SECRET`, `CLERK_MICROSOFT_CLIENT_ID` and `CLERK_MICROSOFT_CLIENT_SECRET`, and stops if one is missing. The script never prints them.

The instance config has no key for these. The maintainer does them by hand:

- Create the production instance: `clerk deploy`, in a terminal. It needs the production domain.
- Create the OAuth applications for production: a Google OAuth client in Google Cloud Console and an app registration in Microsoft Entra ID. Their redirect URIs are in the Clerk dashboard, Configure, SSO connections, under each provider.
- Webhooks: none. The API has no webhook endpoint. Remove any webhook endpoint in the Clerk dashboard, Configure, Webhooks.
- Clerk's own emails: the sign-in code, the code that verifies an address, and the notice of a locked account. The instance config has no key for their templates (`clerk config schema`). The template keeps Clerk's default texts. A product sets its name and logo in the Clerk dashboard, Customization, so that these emails carry its brand. The API's own emails do not come from Clerk (section 3).
- `fva` in the session token: Clerk's session token version 2 carries it. Check it in the Clerk dashboard, Configure, Sessions, and do not remove it in "Customize session token".

Root system admins: `ControlPlane:SystemAdmins:RootEmails` lists their addresses (`flows/system-admins.md`). In Restricted mode nobody can sign up without an invitation. The maintainer creates the account of each listed address that has none, in the Clerk dashboard (Users, Create user) or with `clerk users create --instance <dev or prod> --email <address>` in the linked checkout. The account has no password: the admin signs in with an email code and then enrolls an authenticator app. Until one such account exists and nobody else is a system admin, nobody passes the system door: every `/v1/platform/...` request answers 403. The account's first request with a verified second factor writes the user, with the listed address and no names, and the grant. A system admin then gives them their names (`PATCH /v1/platform/users/{userId}`). A person who is a user already, for example a tenant member, keeps their user and gets only the grant. No system admin can revoke a root system admin. To lift that protection, take the address out of the list and deploy; a system admin can then revoke them (`DELETE /v1/platform/users/{userId}/system-admin`). The identity provider holds nothing about system admins.

## 3. Email

- Outside Development the API does not start without `Notifications:Resend:ApiKey` and `Notifications:Resend:FromAddress`. The sender's domain must be verified at Resend. The sender's name is the brand's, from `packages/brand/brand.json`.

## 4. Container platform

- The process has two ports (section 8 of `ARCHITECTURE.md`). The public port, 8080, serves the API. The management port, 8081 (`Host:ManagementPort`), serves only `/health/live` and `/health/ready`. A worker opens only the management port. Route the platform's traffic to 8080 only.
- Railway: `docs/deployment.md` at the repository root describes the deployment. `.railway/railway.ts` declares the PostgreSQL service and sets the health check and the variables. `PORT` is 8081, because Railway's health check uses `PORT`. The domain of `api-web` targets 8080.
- The image `apps/api/Dockerfile` has no `HEALTHCHECK`: it has no shell and no `curl` (see the deviations table of `ARCHITECTURE.md`). Set the platform's HTTP health check instead, on port 8081. The readiness path is `/health/ready` and the liveness path is `/health/live`.
- Kubernetes: use `/health/ready` for the readiness probe and `/health/live` for the liveness probe, both on port 8081. The Service exposes only port 8080.
- Set `runAsNonRoot: true`. Both images run as a numeric non-root user.

## 5. Error tracker and telemetry

- The error tracker is Better Stack (Errors). It takes events in the Sentry protocol, so the API sends them through the Sentry SDK (section 7 of `ARCHITECTURE.md`, "Error tracking"). Another tracker that speaks the protocol needs only another DSN.
- Staging and production: copy the DSN from the Ingest tab of the API's Errors application into the shared variable `Host__ErrorTracking__Dsn` of each environment. `.railway/railway.ts` gives it to both API services. Each event names its environment (`staging` or `production`, from `ASPNETCORE_ENVIRONMENT`) and its release (the commit of the image), so one application serves both environments.
- Local development and CI set no DSN, so nothing is sent. The tests of error tracking use a DSN of no real project and keep the events in the process.
- To see the logs, traces and metrics on a local machine, run the .NET Aspire Dashboard (MIT) and point the API at it. The dashboard keeps the data in memory only.

```sh
docker run --rm -d --name aspire-dashboard -p 18888:18888 -p 4317:18889 \
  -e ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true mcr.microsoft.com/aspire/dashboard:13.6.1
```

  Then start each process with `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317` (OTLP over gRPC, the exporter's default) and open `http://localhost:18888`. The anonymous access suits a local machine only. Without it, the dashboard prints a login link to its log (`docker logs aspire-dashboard`). Source: Aspire documentation, "Standalone Aspire dashboard" (aspire.dev/dashboard/standalone).

## 6. Cache provider

The shared cache needs a server that speaks the Redis protocol (section 3 of `ARCHITECTURE.md`, "Cache"). The template uses Valkey, which is BSD licensed. Redis 8 is licensed under RSALv2, SSPLv1 or AGPLv3, so the template does not use it.

- `ConnectionStrings:Cache` names the server in the StackExchange.Redis form: `host:port,password=...`. Without it the API has no cache and reads every access check from the database.
- The server is a cache only: it needs no persistence and no backup. Give it a memory limit and the eviction policy `allkeys-lru`, so a full cache evicts old entries instead of refusing writes.
- Reach it over a private network only, with a password.
- Railway: `.railway/railway.ts` declares the service `valkey` from the official image; `docs/deployment.md` at the repository root, section 17, gives the steps. A managed Valkey or Redis-protocol service of another platform works too, with the same settings.
- Local development: `docker run --rm -d --name valkey -p 6379:6379 valkey/valkey:9.1.2`, then start each process with `ConnectionStrings__Cache=localhost:6379`. Without it the API runs as before.

## 7. Billing provider

Stripe, behind `IBillingProvider` (ARCHITECTURE.md, B2). Billing is off by default (`Billing:Payments:Enabled`, B1), so a deployment without a Stripe account runs as before step 40.

- Turn it on with a Stripe account's secret key (`Billing:Stripe:SecretKey`), the web app's root (`Billing:Payments:WebUrl`) and the signing secret of a webhook endpoint that points at `https://<api>/v1/public/billing/webhook` (`Billing:Stripe:WebhookSecret`). Staging uses the account's test mode, with `sk_test_...`; production its live mode.
- The endpoint listens to `checkout.session.completed` and `customer.subscription.created`, `updated`, `deleted`, `paused` and `resumed`. The API keeps any other event and does nothing with it.
- Our app writes the plans' prices to Stripe itself, as a Product for each plan and a Price for each amount (B2), so nobody creates a product in the dashboard.
- The customer portal and the webhook endpoint are settings as code in `.stripe/`, with `pnpm stripe:plan` and `pnpm stripe:apply`; `.stripe/README.md` holds the first setup and the two settings that Stripe's API does not manage.
