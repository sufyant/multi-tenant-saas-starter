#!/usr/bin/env bash
# Runs the web's full-stack journeys (step 43, part 43c-full-stack): the real API of apps/api/tests/Api.FullStackHost on port 8080, with
# PostgreSQL in Docker, sign-up and billing on, Clerk's development instance, and the host's fakes of Stripe and of the email service;
# then the web app's production build against it, and apps/web/playwright.full-stack.config.ts.
#
# Inputs, from the environment: CLERK_PUBLISHABLE_KEY and CLERK_SECRET_KEY of the Clerk development instance of the page tests, and
# RUNNER_TEMP (a directory for temporary files). Exit codes: 0 when the journeys pass; non-zero when a variable is missing, the API does
# not start within 3 minutes, a build fails or a journey fails. The API's log is $RUNNER_TEMP/full-stack-api.log, which ci.yml keeps
# with the Playwright report of a failed run. The API stops when the script ends.
#
# Run it locally from any folder, with Docker, .NET and the keys of the development instance:
#   RUNNER_TEMP="$(mktemp -d)" CLERK_PUBLISHABLE_KEY=pk_test_... CLERK_SECRET_KEY=sk_test_... scripts/ci/test-e2e-full-stack.sh
set -euo pipefail

: "${RUNNER_TEMP:?}"
for name in CLERK_PUBLISHABLE_KEY CLERK_SECRET_KEY; do
  if [[ -z "${!name:-}" ]]; then
    echo "$name is not set." >&2
    exit 1
  fi
done
cd "$(dirname "${BASH_SOURCE[0]}")/../.."

export WEB_APP_URL=http://localhost:3000
export API_URL=http://localhost:8080
# The journeys run as a local environment, as the page tests do (scripts/ci/test-e2e.sh).
export APP_ENVIRONMENT=local
export CLERK_TELEMETRY_DISABLED=1
export PLAYWRIGHT_HTML_OPEN=never

dotnet build apps/api/tests/Api.FullStackHost --configuration Release
dotnet run --no-build --configuration Release --project apps/api/tests/Api.FullStackHost > "$RUNNER_TEMP/full-stack-api.log" 2>&1 &
api=$!
trap 'kill "$api" 2> /dev/null || true' EXIT

# The web app builds while the API starts its database and migrates it.
pnpm turbo run build --filter=@repo/web
pnpm --filter @repo/web exec playwright install --with-deps chromium

# GetSignUp answers once the API listens.
curl --silent --show-error --fail --output /dev/null --max-time 5 \
  --retry 90 --retry-delay 2 --retry-all-errors --retry-max-time 180 \
  "$API_URL/v1/public/sign-up"
echo "The API answers on $API_URL."

pnpm --filter @repo/web exec playwright test --config playwright.full-stack.config.ts --reporter=list,html
