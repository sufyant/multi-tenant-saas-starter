#!/usr/bin/env bash
# Plans and applies the Better Stack settings in .betterstack/config.json (.betterstack/README.md).
# The Errors applications serve every environment. The Telemetry sources and alerts, the uptime
# monitors and the heartbeats belong to one environment: the script names each one "<environment> <name>" and
# compares only those with that prefix. It calls Better Stack's API with curl and two team-based
# tokens. It never prints a token, never prints an Errors application's or a Telemetry source's
# attributes other than its name, platform and region, because the API's answer holds its
# ingesting token, and drops a heartbeat's URL as soon as it reads it, because the URL holds the
# heartbeat's token.
#
# Inputs: plan or apply, and an environment (staging or production); BETTERSTACK_UPTIME_TOKEN,
# BETTERSTACK_TELEMETRY_TOKEN, and each URL variable that config.json names (API_URL, WEB_URL,
# PLATFORM_URL). Exit codes: 0 when the plan or the apply ends, an apply the user declines
# included; 1 when a token or a variable is missing or an API call fails; 2 for a wrong argument.
set -euo pipefail

usage() {
  cat <<'EOF_USAGE'
Usage: scripts/betterstack/config.sh plan staging|production
       scripts/betterstack/config.sh apply staging|production

  plan   Change nothing. Print the difference between .betterstack/config.json
         and the live Better Stack team: the Errors applications, and the
         Telemetry sources and alerts, uptime monitors and heartbeats of the
         environment.
  apply  Print the same difference, ask, then apply it.

Requires: curl and jq, and these variables:
  BETTERSTACK_UPTIME_TOKEN     the team's "Incidents API" token, for the
                               monitors and the heartbeats
  BETTERSTACK_TELEMETRY_TOKEN  the team's "Telemetry API" token, for the
                               Errors applications, the Telemetry sources
                               and the Telemetry alerts
  API_URL, WEB_URL, PLATFORM_URL
                               the public URLs of the environment, the
                               GitHub environment variables of deploy.yml
EOF_USAGE
}

mode=""
environment=""
for arg in "$@"; do
  case "$arg" in
    -h | --help) usage; exit 0 ;;
    # pnpm passes "--" to the script, so the script ignores it.
    --) ;;
    plan | apply) mode="$arg" ;;
    staging | production) environment="$arg" ;;
    *) echo "Unknown argument: $arg" >&2; usage >&2; exit 2 ;;
  esac
done
if [[ -z "$mode" || -z "$environment" ]]; then usage >&2; exit 2; fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
file="$root/.betterstack/config.json"
uptime_api="https://incidents.betterstack.com/api/v2"
errors_api="https://errors.betterstack.com/api/v2"
telemetry_api="https://telemetry.betterstack.com/api/v4"
# The alerts and their explorations are not in v4: each call names its own version.
alerts_api="https://telemetry.betterstack.com/api"

while IFS= read -r var; do
  if [[ -z "${!var:-}" ]]; then
    echo "$var is not set. See docs/deployment.md, section 16." >&2
    exit 1
  fi
done < <(printf '%s\n' BETTERSTACK_UPTIME_TOKEN BETTERSTACK_TELEMETRY_TOKEN; jq -r '.uptime.monitors[].url_variable' "$file")

# Each token goes into a header file that only the user can read, so it is never on a command line.
work="$(mktemp -d)"
chmod 700 "$work"
trap 'rm -rf "$work"' EXIT
printf 'Authorization: Bearer %s\n' "$BETTERSTACK_UPTIME_TOKEN" >"$work/uptime.header"
printf 'Authorization: Bearer %s\n' "$BETTERSTACK_TELEMETRY_TOKEN" >"$work/errors.header"

# Calls the API: a method, a URL, the header file and an optional JSON body. Prints the answer's
# body. On a status other than 2xx it prints the method, the URL and the status, and exits 1.
call() {
  local method="$1" url="$2" header="$3" body="${4:-}" out status
  local args=(--silent --show-error --request "$method" --header "@$header"
    --header 'Content-Type: application/json' --write-out '\n%{http_code}' --max-time 30)
  if [[ -n "$body" ]]; then
    printf '%s' "$body" >"$work/body.json"
    args+=(--data "@$work/body.json")
  fi
  if ! out="$(curl "${args[@]}" "$url")"; then
    echo "$method $url failed." >&2
    exit 1
  fi
  status="${out##*$'\n'}"
  if [[ "$status" != 2?? ]]; then
    # Only the errors field: an answer can hold an application's token, an error never does.
    echo "$method $url answered $status: $(jq -c '.errors // empty' <<<"${out%$'\n'*}" 2>/dev/null || true)" >&2
    exit 1
  fi
  printf '%s' "${out%$'\n'*}"
}

# Reads every page of a list. Prints one JSON array of the items.
list() {
  local url="$1" header="$2" page items="[]"
  while [[ -n "$url" ]]; do
    # A command substitution does not inherit set -e, so a failed call must stop the loop here.
    page="$(call GET "$url" "$header")" || exit 1
    items="$(jq -c --argjson items "$items" '$items + .data' <<<"$page")"
    url="$(jq -r '.pagination.next // empty' <<<"$page")"
  done
  printf '%s' "$items"
}

# The live Errors applications, by name and platform only.
live_applications="$(list "$errors_api/applications?per_page=250" "$work/errors.header" \
  | jq -c 'map({id, name: .attributes.name, platform: .attributes.platform})')"
# The live Telemetry sources, by name, platform and region only: the answer holds each source's token.
live_sources="$(list "$telemetry_api/sources?per_page=250" "$work/errors.header" \
  | jq -c 'map({id, name: .attributes.name, platform: .attributes.platform, data_region: .attributes.data_region})')"
live_monitors="$(list "$uptime_api/monitors?per_page=250" "$work/uptime.header")"
# The live heartbeats, without their URL: the URL holds the heartbeat's token.
live_heartbeats="$(list "$uptime_api/heartbeats?per_page=250" "$work/uptime.header" \
  | jq -c 'map({id, attributes: (.attributes | del(.url))})')"

# The live explorations of the environment, each with its SQL and its sources. The list gives only
# the names, so each one is read on its own.
live_explorations="[]"
while IFS= read -r id; do
  exploration="$(call GET "$alerts_api/v3/explorations/$id" "$work/errors.header" | jq -c '.data
    | {id: (.id | tostring), name: .attributes.name, sql: .attributes.queries[0].sql_query,
       sources: ((.attributes.variables // []) | map(select(.name == "source")) | first // {} | .values // [] | map(tostring))}')"
  live_explorations="$(jq -c --argjson e "$exploration" '. + [$e]' <<<"$live_explorations")"
done < <(list "$alerts_api/v2/explorations?per_page=250" "$work/errors.header" \
  | jq -r --arg prefix "$environment " '.[] | select(.attributes.name | startswith($prefix)) | .id')
# The live alerts that watch an exploration.
live_alerts="$(list "$alerts_api/v2/alerts?per_page=250" "$work/errors.header" \
  | jq -c 'map(select(.attributes.exploration_id != null)
      | {id: (.id | tostring), exploration_id: (.attributes.exploration_id | tostring), attributes})')"

# The alerts of the file, each with its name, the shared defaults, its SQL and the id of its source,
# or null while the source does not exist.
desired_alerts="$(jq -c --arg environment "$environment" --argjson sources "$live_sources" \
  '.telemetry.alert_defaults as $defaults
   | .telemetry.alerts | map(. as $a
     | {name: "\($environment) \($a.name)", sql: $a.sql,
        source: ($sources | map(select(.name == "\($environment) \($a.source)")) | first | .id // null | if . == null then null else tostring end),
        source_name: "\($environment) \($a.source)",
        body: ($defaults + ($a | del(.name, .source, .sql)) + {name: "\($environment) \($a.name)"})})' "$file")"

# The monitors of the file, each with its name, the shared defaults, and its URL: the value of its
# variable and its path, or the health path of the file that it names.
desired_monitors="[]"
while IFS= read -r monitor; do
  variable="$(jq -r '.url_variable' <<<"$monitor")"
  path="$(jq -r '.path // empty' <<<"$monitor")"
  if [[ -z "$path" ]]; then
    path="$(jq -r '.healthPath' "$root/$(jq -r '.health_path_of' <<<"$monitor")")"
  fi
  desired_monitors="$(jq -c --argjson m "$monitor" --argjson defaults "$(jq -c '.uptime.defaults' "$file")" \
    --arg name "$environment $(jq -r '.name' <<<"$monitor")" --arg url "${!variable%/}$path" \
    '. + [$defaults + ($m | del(.name, .url_variable, .path, .health_path_of))
      + {pronounceable_name: $name, url: $url}]' <<<"$desired_monitors")"
done < <(jq -c '.uptime.monitors[]' "$file")

# The Telemetry sources of the file, each with its name.
desired_sources="$(jq -c --arg environment "$environment" \
  '.telemetry.sources | map(. + {name: "\($environment) \(.name)"})' "$file")"

# The heartbeats of the file, each with its name and the shared defaults.
desired_heartbeats="$(jq -c --arg environment "$environment" \
  '.uptime.heartbeat_defaults as $defaults
   | .uptime.heartbeats | map($defaults + . + {name: "\($environment) \(.name)"})' "$file")"

# The difference, as a list of actions. Only the keys that the file sets are compared.
actions="$(jq -c -n \
  --argjson want_apps "$(jq -c '.errors.applications' "$file")" \
  --argjson live_apps "$live_applications" \
  --argjson want_sources "$desired_sources" \
  --argjson live_sources "$live_sources" \
  --argjson want_monitors "$desired_monitors" \
  --argjson live_monitors "$live_monitors" \
  --argjson want_heartbeats "$desired_heartbeats" \
  --argjson live_heartbeats "$live_heartbeats" \
  --argjson want_alerts "$desired_alerts" \
  --argjson live_explorations "$live_explorations" \
  --argjson live_alerts "$live_alerts" \
  --arg prefix "$environment " '
  ([ $want_apps[] as $w
     | ($live_apps | map(select(.name == $w.name)) | first) as $l
     | if $l == null then {kind: "application", op: "create", name: $w.name, body: $w}
       elif $l.platform != $w.platform then
         {kind: "application", op: "fixed", name: $w.name, from: $l.platform, to: $w.platform}
       else empty end ]
   + [ $live_apps[] | select(.name as $n | $want_apps | map(.name) | index($n) | not)
       | {kind: "application", op: "unmanaged", name} ]
   + [ $want_sources[] as $w
       | ($live_sources | map(select(.name == $w.name)) | first) as $l
       | if $l == null then {kind: "source", op: "create", name: $w.name, body: $w}
         elif [$l.platform, $l.data_region] != [$w.platform, $w.data_region] then
           {kind: "source", op: "fixed", name: $w.name,
            from: "\($l.platform) in \($l.data_region)", to: "\($w.platform) in \($w.data_region)"}
         else empty end ]
   + [ $live_sources[]
       | select(.name | startswith($prefix))
       | select(.name as $n | $want_sources | map(.name) | index($n) | not)
       | {kind: "source", op: "unmanaged", name} ]
   + [ $want_monitors[] as $w
       | ($live_monitors | map(select(.attributes.pronounceable_name == $w.pronounceable_name)) | first) as $l
       | if $l == null then {kind: "monitor", op: "create", name: $w.pronounceable_name, body: $w}
         else
           [ $w | to_entries[] | select(.value != $l.attributes[.key])
             | {key, from: $l.attributes[.key], to: .value} ] as $changes
           | if $changes == [] then empty
             else {kind: "monitor", op: "update", name: $w.pronounceable_name, id: $l.id,
                   changes: $changes, body: ($changes | map({(.key): .to}) | add)} end
         end ]
   + [ $live_monitors[]
       | select(.attributes.pronounceable_name | startswith($prefix))
       | select(.attributes.pronounceable_name as $n | $want_monitors | map(.pronounceable_name) | index($n) | not)
       | {kind: "monitor", op: "delete", name: .attributes.pronounceable_name, id} ]
   + [ $want_heartbeats[] as $w
       | ($live_heartbeats | map(select(.attributes.name == $w.name)) | first) as $l
       | if $l == null then {kind: "heartbeat", op: "create", name: $w.name, body: $w}
         else
           [ $w | to_entries[] | select(.value != $l.attributes[.key])
             | {key, from: $l.attributes[.key], to: .value} ] as $changes
           | if $changes == [] then empty
             else {kind: "heartbeat", op: "update", name: $w.name, id: $l.id,
                   changes: $changes, body: ($changes | map({(.key): .to}) | add)} end
         end ]
   + [ $live_heartbeats[]
       | select(.attributes.name | startswith($prefix))
       | select(.attributes.name as $n | $want_heartbeats | map(.name) | index($n) | not)
       | {kind: "heartbeat", op: "delete", name: .attributes.name, id} ]
   # An alert watches an exploration of the same name, which holds its SQL and its source.
   + [ $want_alerts[] as $w
       | ($live_explorations | map(select(.name == $w.name)) | first) as $e
       | {queries: [{name: "value", query_type: "sql_expression", sql_query: $w.sql, source_variable: "source"}],
          variables: [{name: "source", variable_type: "source", values: [$w.source]}]} as $query
       | if $w.source == null then {kind: "alert", op: "waits", name: $w.name, source: $w.source_name}
         elif $e == null then
           {kind: "alert", op: "create", name: $w.name, body: $w.body,
            exploration: ({name: $w.name, chart: {chart_type: "line_chart"}} + $query)}
         else
           (if [$e.sql, $e.sources] == [$w.sql, [$w.source]] then empty
            else {kind: "exploration", op: "update", name: $w.name, id: $e.id,
                  changes: [{key: "sql", from: $e.sql, to: $w.sql}, {key: "source", from: $e.sources, to: [$w.source]}]
                    | map(select(.from != .to)),
                  body: $query} end),
           (($live_alerts | map(select(.exploration_id == $e.id)) | first) as $l
            | if $l == null then {kind: "alert", op: "create", name: $w.name, body: ($w.body + {exploration_id: $e.id})}
              else
                [ $w.body | to_entries[] | select(.value != $l.attributes[.key])
                  | {key, from: $l.attributes[.key], to: .value} ] as $changes
                | if $changes == [] then empty
                  else {kind: "alert", op: "update", name: $w.name, id: $l.id,
                        changes: $changes, body: ($changes | map({(.key): .to}) | add)} end
              end)
         end ]
   + [ $live_explorations[]
       | select(.name as $n | $want_alerts | map(.name) | index($n) | not)
       | {kind: "exploration", op: "unmanaged", name} ])')"

echo "== Better Stack, $environment"
if [[ "$(jq 'length' <<<"$actions")" == 0 ]]; then
  echo "No difference."
  exit 0
fi
jq -r '.[] |
  if .op == "create" and .kind == "application" then
    "+ create Errors application \"\(.name)\": platform \(.body.platform)"
  elif .op == "create" and .kind == "alert" then
    "+ create alert \"\(.name)\": " + (.body | del(.name, .exploration_id) | to_entries | map("\(.key) \(.value | tojson)") | join(", "))
      + (if .exploration then ", on a new exploration of the same name with its SQL" else "" end)
  elif .op == "waits" then
    "! alert \"\(.name)\" waits for the Telemetry source \"\(.source)\": apply again after the source exists."
  elif .op == "unmanaged" and .kind == "exploration" then
    "! exploration \"\(.name)\" has no alert in .betterstack/config.json. Left as is: it may be a person'"'"'s own."
  elif .op == "create" and .kind == "source" then
    "+ create Telemetry source \"\(.name)\": platform \(.body.platform), region \(.body.data_region)"
  elif .op == "create" then
    "+ create \(.kind) \"\(.name)\": " + (.body | del(.pronounceable_name, .name) | to_entries | map("\(.key) \(.value | tojson)") | join(", "))
  elif .op == "update" then
    "~ update \(.kind) \"\(.name)\": " + (.changes | map("\(.key) \(.from | tojson) -> \(.to | tojson)") | join(", "))
  elif .op == "delete" then
    "- delete \(.kind) \"\(.name)\": not in .betterstack/config.json"
  elif .op == "fixed" and .kind == "source" then
    "! Telemetry source \"\(.name)\" is \(.from), the file says \(.to). The API cannot change either: not applied. Change it by hand (docs/deployment.md, section 16)."
  elif .op == "unmanaged" and .kind == "source" then
    "! Telemetry source \"\(.name)\" is not in .betterstack/config.json. Left as is: deleting it deletes its data."
  elif .op == "fixed" then
    "! Errors application \"\(.name)\" has platform \(.from), the file says \(.to). The API cannot change it: not applied. Change it by hand (docs/deployment.md, section 16)."
  else
    "! Errors application \"\(.name)\" is not in .betterstack/config.json. Left as is: deleting it deletes its errors."
  end' <<<"$actions"

if [[ "$mode" == "plan" ]]; then exit 0; fi
if [[ "$(jq '[.[] | select(.op == "create" or .op == "update" or .op == "delete")] | length' <<<"$actions")" == 0 ]]; then
  echo "Nothing to apply."
  exit 0
fi
read -r -p "Apply this to Better Stack, $environment? [y/N] " answer
if [[ "$answer" != "y" ]]; then echo "Not applied."; exit 0; fi

while IFS= read -r action; do
  op="$(jq -r '.op' <<<"$action")"
  kind="$(jq -r '.kind' <<<"$action")"
  name="$(jq -r '.name' <<<"$action")"
  id="$(jq -r '.id // empty' <<<"$action")"
  body="$(jq -c '.body // empty' <<<"$action")"
  case "$kind $op" in
    "application create") call POST "$errors_api/applications" "$work/errors.header" "$body" >/dev/null ;;
    # The answer holds the source's token, so it goes nowhere.
    "source create") call POST "$telemetry_api/sources" "$work/errors.header" "$body" >/dev/null ;;
    "monitor create") call POST "$uptime_api/monitors" "$work/uptime.header" "$body" >/dev/null ;;
    "monitor update") call PATCH "$uptime_api/monitors/$id" "$work/uptime.header" "$body" >/dev/null ;;
    "monitor delete") call DELETE "$uptime_api/monitors/$id" "$work/uptime.header" >/dev/null ;;
    # The answer holds the heartbeat's URL, so it goes nowhere.
    "heartbeat create") call POST "$uptime_api/heartbeats" "$work/uptime.header" "$body" >/dev/null ;;
    "heartbeat update") call PATCH "$uptime_api/heartbeats/$id" "$work/uptime.header" "$body" >/dev/null ;;
    "heartbeat delete") call DELETE "$uptime_api/heartbeats/$id" "$work/uptime.header" >/dev/null ;;
    "alert create")
      exploration="$(jq -c '.exploration // empty' <<<"$action")"
      if [[ -n "$exploration" ]]; then
        exploration_id="$(call POST "$alerts_api/v2/explorations" "$work/errors.header" "$exploration" | jq -r '.data.id')"
        body="$(jq -c --arg id "$exploration_id" '. + {exploration_id: $id}' <<<"$body")"
      fi
      call POST "$alerts_api/v3/alerts" "$work/errors.header" "$body" >/dev/null ;;
    "alert update") call PATCH "$alerts_api/v3/alerts/$id" "$work/errors.header" "$body" >/dev/null ;;
    "exploration update") call PATCH "$alerts_api/v3/explorations/$id" "$work/errors.header" "$body" >/dev/null ;;
    *) continue ;;
  esac
  echo "Applied: $op $kind \"$name\"."
done < <(jq -c '.[]' <<<"$actions")
