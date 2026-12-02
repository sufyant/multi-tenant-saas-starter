# Better Stack settings

Better Stack holds the error tracking, the API's logs, metrics and traces, the uptime checks, the worker's heartbeat and the alerts of the API and the web apps. `config.json` holds the settings that Better Stack's API can manage. `scripts/betterstack/config.sh` plans and applies them (`pnpm betterstack:plan`, `pnpm betterstack:apply`). `docs/deployment.md`, section 16, holds the first setup and the manual steps.

The file holds no value: no URL, no token and no email address. The URLs come from `API_URL`, `WEB_URL` and `PLATFORM_URL`, the GitHub environment variables that `deploy.yml` reads. Email alerts go to the members of the Better Stack team, so the owner comes from the account.

## What the API manages

Checked on 2026-10-25 against Better Stack's API documentation and its Terraform providers (`BetterStackHQ/terraform-provider-better-uptime` and `terraform-provider-logtail`, `docs/resources/`).

| Setting | The API manages it | Where it lives | Source |
| --- | --- | --- | --- |
| Errors applications | Yes: list, create, update, delete. `platform` cannot change after creation | `config.json` | Better Stack docs, Errors API, "Applications" |
| Telemetry sources | Yes: list, create, update, delete, with the name, the platform and the data region. `platform` and `data_region` cannot change after creation. The answer holds the source's ingesting token, so the script never prints a source's attributes other than its name, platform and region. Checked on 2026-12-02 | `config.json` | Better Stack docs, Telemetry API, "Create a source" and "List all existing sources" (`/api/v4/sources`) |
| Telemetry alerts | Yes: an alert watches an exploration, a saved SQL query of a source. Explorations: list (`GET /api/v2/explorations`, names only), get, create, update and delete (`/api/v3/explorations/{id}`, create on `/api/v2/explorations`). Alerts: list (`GET /api/v2/alerts`), create, update and delete (`/api/v3/alerts`). An alert's exploration cannot change after creation. Deleting an exploration deletes its alerts. Checked on 2026-12-02 | `config.json` | Better Stack docs, Telemetry API, "Explorations" and "Alerts"; "Querying histograms"; "Unifying metrics schema" |
| The ingesting host and the token of a source | Read only. The token is a secret | Railway: `OTEL_EXPORTER_OTLP_ENDPOINT`, and `OTEL_EXPORTER_OTLP_HEADERS` sealed | Better Stack docs, "OpenTelemetry": `https://$INGESTING_HOST/v1/traces`, `/v1/metrics`, `/v1/logs`, with `Authorization: Bearer $SOURCE_TOKEN` |
| Uptime monitors | Yes: list, create, update, delete, with the URL, the expected status, the check interval, the confirmation period and the alert channels | `config.json` | Better Stack docs, Uptime API, "Monitors" |
| Uptime heartbeats | Yes: list, create, update, delete, with the name, the period, the grace and the alert channels. The answer holds the heartbeat's URL, with its token in the path, so the script drops it and never prints it | `config.json` | Better Stack docs, Uptime API, "Heartbeats"; Terraform resource `betteruptime_heartbeat` |
| Escalation policies and severities | Yes (`/api/v3/policies`, `/api/v2/urgencies`). Not used: the free plan has no escalations | none | Better Stack docs, Uptime API, "Escalation policies", "Severities" |
| Error alerts: a new error, a spike | No. The Errors Slack integration and the Errors to Uptime integration have no API and no Terraform resource | Manual step (`docs/deployment.md`, section 16) | Better Stack docs, Errors, "Slack", "Reporting incidents" |
| Spike protection (the baseline multiplier) | No. Errors, the application, "Advanced settings" | Better Stack's default, 10x | Better Stack docs, Errors, "Spike protection" |
| The DSN of an application | Read only. The list answer holds the application's token, so the script never prints it | Railway sealed variables | Better Stack docs, Errors, "Sentry SDK" |

## The plan

The account is on the free plan. Better Stack's pricing page lists for it "Slack & e-mail alerts", 10 monitors, 10 heartbeats, and 100,000 exceptions a month. Push notifications of the mobile app, escalations, phone calls and SMS need a paid responder seat. The free plan checks a monitor every 3 minutes at most (Better Stack docs, "Check frequency"). So:

- Each monitor alerts by email, with no escalation policy.
- Error alerts go by email and to Slack, through the Errors integrations "Incidents" and "Slack", set up by hand (`docs/deployment.md`, section 16, step 6).
- Push, phone and SMS come with production (step 47), with a responder seat.

## The tokens

Better Stack has no read-only or scoped token. A team-based token is limited to one team and one product; a global token manages every team and every product. The script uses two team-based tokens, the narrowest that work:

- `BETTERSTACK_UPTIME_TOKEN`: an "Incidents API" token of the team, for the monitors.
- `BETTERSTACK_TELEMETRY_TOKEN`: a "Telemetry API" token of the team, for the Errors applications, the Telemetry sources and the Telemetry alerts.

Keep both in a password manager. They never go into the repository, a GitHub secret or Railway. Source: Better Stack docs, "Getting an API token" (Uptime and Errors).

## What the file holds

- `errors.applications`: one Errors application per app, for every environment. The `environment` tag of each event separates staging and production (the Sentry SDK's `environment` option).
- `telemetry.sources`: one Telemetry source, `services`, for each environment. The API and the two web apps send OTLP to it (F67). The script names each source `<environment> <name>`. `platform` is `open_telemetry` and `data_region` is `europe`. The retention is the plan's default, so the file does not set it.
- `telemetry.alerts`: one alert per symptom, for each environment. The script names each alert and its exploration `<environment> <name>`. `source` names the Telemetry source, `sql` is the exploration's query, with Better Stack's placeholders `{{time}}`, `{{source}}`, `{{start_time}}` and `{{end_time}}`, and `value` is the threshold. `docs/deployment.md`, section 16, gives each threshold and its reason.
- `telemetry.alert_defaults`: the settings that every alert shares: the kind (`threshold`, `higher_than`), the times in seconds and the channel (email to the team).
- `uptime.monitors`: one monitor per app and environment. The script names each monitor `<environment> <name>`. `url_variable` names the variable that holds the app's public URL. `path` is the route, or `health_path_of` names the file whose `healthPath` is the route. The API's monitor calls the public route of `scripts/deploy/smoke-test.sh` and expects its 401 (`expected_status_code`), because the health endpoints answer only on the management port. The web apps' monitors call the health path of `.railway/web.json` and `.railway/platform.json`, which the smoke tests read too, and expect a 2xx (`status`).
- `uptime.defaults`: the settings that every monitor shares.
- `uptime.heartbeats`: one heartbeat per job that answers no public route, for each environment. The script names each heartbeat `<environment> <name>`. `period` is the time in seconds between two expected calls, and `grace` the time in seconds that a call can be late. The URL is not in the file: Better Stack makes it, and it goes into Railway as a sealed variable (`docs/deployment.md`, section 16).
- `uptime.heartbeat_defaults`: the alert channels that every heartbeat shares.

## Decisions

- **Check every 180 seconds.** The free plan's shortest interval. A staging outage has no users to hurt, so a shorter interval buys nothing.
- **Alert after 300 seconds of failure** (`confirmation_period`). A deploy restarts a service, and a short network fault fails one check. Neither needs a person. Five minutes of failure is an outage that someone must look at. **Resolve after 180 seconds up** (`recovery_period`), one check. Source: Google, *Site Reliability Engineering*, chapter 6, "Monitoring Distributed Systems": alert on symptoms, and only when a person must act.
- **The worker's heartbeat: a period of 180 seconds and a grace of 120 seconds.** `api-worker` calls the URL every 60 seconds while it is ready (`Host:Heartbeat:Interval`). The period holds three calls, so one or two lost calls never alert. A crash or a hang alerts about 300 seconds after the last call, as the monitors' `confirmation_period`. The period equals the monitors' check interval. The API accepts a period of 30 seconds or more (Terraform resource `betteruptime_heartbeat`).
- **Delete a monitor or a heartbeat that is not in the file**, as Railway's `apply` deletes a variable that is not in `.railway/railway.ts`. Only those of the environment are compared: those whose name starts with `<environment> `. One of another environment, or with another name, is never touched.
- **Leave an Errors application that is not in the file**, and print that it is left. Deleting an application deletes its errors.
- **One Telemetry source per environment**, not one for both with an environment value. Each environment then has its own token, so a staging token cannot write into production's data, and a plan compares only the sources of its environment, as it does the monitors.
- **One Telemetry source for the API and the two web apps**, named `services`, not one per app. A request of the browser crosses a web app's BFF and the API in one trace, and its spans then stay in one source. The web apps also take the API's two Railway variables, so the three services share one token (F67). The script matches a source by its name, so the rename from `api` makes a new source with a new host and token, and leaves `<environment> api` unmanaged (`docs/deployment.md`, section 16, "After the next deploy"). The `service.name` of each span (`Api`, `web`, `platform`) separates the apps. The web apps send traces only, so the alerts, which read the API's metrics, read no data of theirs.
- **The region `europe`.** The API, its database and its file store run in Europe (`.railway/railway.ts`, `.cloudflare/README.md`), so the telemetry stays there too. The region cannot change after creation.
- **Leave a Telemetry source of the environment that is not in the file**, and print that it is left. Deleting a source deletes its data.
- **Three Telemetry alerts, on symptoms only**: the share of 5xx answers, slow answers, and messages that wait. Each watches its own exploration, so a person sees the same line that the alert reads. Google, *Site Reliability Engineering*, chapter 6. The thresholds are in `docs/deployment.md`, section 16.
- **Check every 60 seconds over the last 10 minutes, and fire after 300 seconds** (`check_period`, `query_period`, `confirmation_period`). Ten minutes holds enough answers for a share and a percentile on a quiet staging; five minutes above the line is a lasting fault, as for the monitors. Resolve after 300 seconds below it. No data does not fire (`on_missing_data` `dont_fire`): a quiet night has no answers, and the heartbeat alerts when the worker stops.
- **Leave an exploration of the environment that the file does not name**, and print that it is left: a person may have made it. An alert whose exploration the file names is updated; its exploration's SQL and source are sent again when they differ.
- **The SQL was written from Better Stack's documentation, before the first data came.** The documentation does not say whether an OpenTelemetry metric keeps its dotted name (`http.server.request.duration`) or how an attribute such as `http.response.status_code` becomes a label. The first deploy with data checks it (`docs/deployment.md`, section 16, "After the next deploy").
