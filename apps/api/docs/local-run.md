# Running the API locally

These steps take an empty machine to a created tenant and an accepted invitation. They run one build output as a `web` process and a `worker` process, as section 1 of `ARCHITECTURE.md` describes. Every command runs from the repository root unless it says otherwise.

## 1. What you need

- The .NET SDK named in `apps/api/global.json` (10.0.402 or a later 10.0 SDK).
- PostgreSQL 18 and `psql`.
- An identity provider instance for development. It must serve OpenID Connect discovery (`/.well-known/openid-configuration` and its key set) over HTTPS with a certificate the machine trusts, and its Backend API. You need:
  - its issuer URL (`Host:Authentication:Issuer`), its Backend API URL and its secret key (`ControlPlane:Clerk:*`);
  - a way to get a session token for a user. The token carries `sub`, `sid`, `iss`, `exp` and `nbf`; a token without `sid`, such as a JWT template's token, is refused. A token for the system door also carries `fva` with a verified second factor (for example `[0,0]`).
  - invite-only sign-up (Restricted), as `.clerk/config.json` sets it. The application lets an invited address without an account sign up through Clerk's invitation, and reads a user's verified email addresses when they accept an invitation (`docs/setup.md`).
  - a user whose verified email address is one you put in `ControlPlane:SystemAdmins:RootEmails`. In Restricted mode you create that account yourself (`docs/setup.md`, "Root system admins"). That user becomes a root system admin on their first request to `/v1/platform/...` with a second factor (`flows/system-admins.md`).

## 2. Database

Start PostgreSQL 18 with a database for the API, for example in a container. `apps/api/db/postgres-image` names the image that the tests and CI run:

```sh
docker run -d --name api-db -e POSTGRES_PASSWORD=<superuser password> -e POSTGRES_DB=app -p 5432:5432 "$(cat apps/api/db/postgres-image)"
```

Create the two roles (R2, R7). This is the only step that uses the superuser. Connect to the API's database, not to `postgres`:

```sh
psql "postgresql://postgres:<superuser password>@localhost:5432/app" \
  -v owner_password=<owner password> -v application_password=<application password> \
  -f apps/api/db/bootstrap.sql
```

Start the file store, SeaweedFS's S3 API, in a container, with the local key of `apps/api/storage/s3-identities.json`, which has no secret value (`ARCHITECTURE.md`, section 7, "File storage"). Then create its bucket once:

```sh
docker run -d --name api-storage -p 8333:8333 -v "$PWD/apps/api/storage/s3-identities.json:/etc/seaweedfs/s3-identities.json:ro" \
  "$(cat apps/api/storage/seaweedfs-image)" server -s3 -s3.config=/etc/seaweedfs/s3-identities.json -master.volumeSizeLimitMB=64
AWS_ACCESS_KEY_ID=local-access-key AWS_SECRET_ACCESS_KEY=local-secret-key aws --endpoint-url http://localhost:8333 s3 mb s3://starter-local
```

## 3. Build once

```sh
dotnet publish apps/api/src/Api -c Release -o ./out/api
```

Every process below runs this output. Only the configuration changes.

## 4. Migrate

The migration step runs as the owner role and needs only its connection (R3). `ConnectionStrings:Migrations` is given only to the `migrate` command, never to a running process. It creates every module's schema, the host's `api` schema and the `wolverine` schema, then exits. It logs one line for each module, with the number of migrations it applied, and one line when it has finished. Running it again is safe.

```sh
cd out/api
ConnectionStrings__Migrations="Host=localhost;Port=5432;Database=app;Username=api_owner;Password=<owner password>" \
  dotnet Api.dll migrate
# ... Migrated the api schema: 1 migrations applied
# ... Migrated the control_plane schema: 1 migrations applied
# ... Migrated the audit schema: 1 migrations applied
# ... Migration finished: the schemas api, control_plane, notifications, audit, billing and the message storage in wolverine are up to date
```

The application does not start on a database that was not migrated. It stops at once and says so:

```text
The application does not start: the database is not migrated, it has no schema api, audit, control_plane, wolverine: run `dotnet Api.dll migrate` first.
```

The Notifications module stores no data and has no schema of its own.

## 5. Configure

Configuration comes from environment variables (section 7). `apps/api/docs/configuration.md` lists every key of the template, and `product-configuration.md` every key of a product (X10): whether it is required, its default and what Development relaxes. A key becomes a variable with `__` in place of `:`, and an array item gets its index (`Host__Authentication__AuthorizedParties__0`). A local run sets the required keys and the ports:

```sh
ASPNETCORE_ENVIRONMENT=Development
Host__Role=web                       # web or worker; one process per role
ConnectionStrings__Database=Host=localhost;Port=5432;Database=app;Username=api_application;Password=<application password>
Host__Authentication__Issuer=<issuer URL>
Host__Authentication__AuthorizedParties__0=https://app.localhost
ControlPlane__SystemAdmins__RootEmails__0=<a root system admin's email>
ControlPlane__Clerk__SecretKey=<Backend API secret key>
ControlPlane__Invitations__AcceptUrl=https://app.localhost/invitations/accept
Notifications__Links__WebUrl=https://app.localhost/
Notifications__Links__PlatformUrl=https://platform.localhost/
Host__Storage__Endpoint=http://localhost:8333
Host__Storage__Bucket=starter-local
Host__Storage__AccessKeyId=local-access-key
Host__Storage__SecretAccessKey=local-secret-key
ASPNETCORE_URLS=http://127.0.0.1:5080   # the public port; each web process on the machine needs its own
Host__ManagementPort=5180               # the health endpoints; each process on the machine needs its own
```

Notes:

- Every other key has the default in the Default column of `configuration.md`. Set a key only to change its value. For example, set `ControlPlane__Clerk__BackendApiUrl` when the identity provider's Backend API is not at the default URL.
- Leave `Notifications__Resend__ApiKey` unset. In Development without it, the worker writes each email to its log instead of sending it. If it is set together with `Notifications__Resend__FromAddress`, email is really sent, in Development too.
- Leave `ConnectionStrings__Messaging` unset; Wolverine then uses `ConnectionStrings__Database`.
- Do not give the running processes `ConnectionStrings__Migrations` (R3).
- Leave `OTEL_EXPORTER_OTLP_ENDPOINT` unset unless a collector listens there; without it no telemetry is sent. `setup.md`, section 5, runs the .NET Aspire Dashboard as a local collector.
- Leave `Host__ErrorTracking__Dsn` unset: a local run sends no error to the error tracker.
- Development relaxes three things: `Host:Authentication:AuthorizedParties` may be empty, `Notifications:Resend:*` may be empty (email goes to the log), and the OpenAPI document and Scalar are served on the web process.

## 6. Start the web and the worker

From `out/api`, with the variables above:

```sh
dotnet Api.dll                                         # web: API on 5080, health on 5180
Host__Role=worker Host__ManagementPort=5181 dotnet Api.dll # worker: health on 5181
```

Each process checks its configuration and its database role on start, and stops if a setting is missing or the role may bypass row level security.

Each process needs its own management port. A web process also needs its own public port. A worker opens no public port.

Check both. The health endpoints answer only on the management port (section 8 of `ARCHITECTURE.md`):

```sh
curl http://127.0.0.1:5180/health/live    # Healthy
curl http://127.0.0.1:5180/health/ready   # Healthy
curl http://127.0.0.1:5181/health/ready   # Healthy
curl -i http://127.0.0.1:5080/health/ready   # 404: the public port does not answer them
```

The worker serves only the health endpoints. A web process without a worker warns that no node can run durability agents. Tenant creation then waits in the queue until a worker starts.

For a single process, `Host__Role=all` runs both roles in one process.

## 7. Create a tenant

As a root system admin, with a token that has a verified second factor:

```sh
curl -X POST http://127.0.0.1:5080/v1/platform/tenants \
  -H "Authorization: Bearer <system admin token>" \
  -H "Idempotency-Key: <a key of your choice>" \
  -H "Content-Type: application/json" \
  -d '{"name":"Acme","slug":"acme","ownerEmail":"owner@acme.test"}'
```

The answer is `201` with the tenant `active` and its Owner invitation pending. Within seconds the worker lets the Owner sign up with Clerk and sends the email, and the worker's log shows the invitation email. For an owner without an account, the link is Clerk's invitation link:

```text
Email to owner@acme.test is not sent in Development: You are invited to Acme
...
https://<instance>.clerk.accounts.dev/v1/tickets/accept?ticket=<ticket>
```

Clerk's invitation leads to our accept link, `https://app.localhost/invitations/accept?code=<tenantId>.<secret>`, and adds `__clerk_ticket`. The person signs up there with the ticket, which verifies the invited address. For an owner who already has an account, the email carries our accept link itself. Clerk sends no email of its own.

## 8. Accept the invitation

As the owner, signed in with the invited email address verified. A person who is not a user yet gives their name; ControlPlane keeps it, and the API sends Clerk none (A7):

```sh
curl -X POST http://127.0.0.1:5080/v1/me/invitations/accept \
  -H "Authorization: Bearer <owner token>" -H "Content-Type: application/json" \
  -d '{"code":"<tenantId>.<secret>","name":"Ayşe Yılmaz"}'
curl http://127.0.0.1:5080/v1/me/tenants -H "Authorization: Bearer <owner token>"
curl http://127.0.0.1:5080/v1/tenants/<tenantId>/members -H "Authorization: Bearer <owner token>"
```

## 9. Stop

Send SIGTERM (Ctrl+C) to each process. It stops taking messages and finishes the ones it has within `Host:ShutdownTimeout`.

## 10. Run in containers

The image `apps/api/Dockerfile` runs every process, as section 1 of `ARCHITECTURE.md` describes. The database and the roles come from section 2.

Put the settings of section 5 in a file, `api.env`, one per line. Leave out the comments: Docker keeps a comment as part of the value. Leave out `ASPNETCORE_URLS` and `Host__ManagementPort`: the image listens on port 8080 for the API and on port 8081 for the health endpoints. Write `host.docker.internal` in place of `localhost` in the connection strings, so a container reaches the database on your machine.

```sh
docker build -t api apps/api
docker run --rm --add-host=host.docker.internal:host-gateway \
  -e ConnectionStrings__Migrations="Host=host.docker.internal;Port=5432;Database=app;Username=api_owner;Password=<owner password>" \
  api migrate
docker run --rm --add-host=host.docker.internal:host-gateway --env-file api.env -e Host__Role=web -p 5080:8080 -p 5180:8081 api
docker run --rm --add-host=host.docker.internal:host-gateway --env-file api.env -e Host__Role=worker -p 5181:8081 api
```

`-e Host__Role` overrides the role in `api.env`. The checks of section 6 work on the same ports.

## 11. Change a request or response type

The C# types are the source of every client's types (N11). A change reaches the frontend in three steps. Run them from the repository root.

1. Change the type at the end of its endpoint file (N7).
2. Build the API. The build writes `apps/api/openapi/v1.json`.

   ```sh
   dotnet build apps/api/Api.slnx
   ```

3. Generate the client types. The command reads the committed `openapi/v1.json`, so it needs no .NET.

   ```sh
   pnpm api:generate
   ```

Commit `apps/api/openapi/v1.json` and the files in `packages/api-client/src/generated/` with the change. `pnpm generate` runs every generator, these two steps among them. `pnpm check-types` then shows each frontend call that the change breaks. CI fails when one of them is not current (`packages/api-client/README.md`).
