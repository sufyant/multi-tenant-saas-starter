import { defineConfig, devices } from "@playwright/test";

// The full-stack journeys (step 43, part 43c-full-stack): the web app against the real API of apps/api/tests/Api.FullStackHost, with its
// PostgreSQL, Clerk's development instance as in the page tests, and the host's fakes of Stripe and of the email service.
// scripts/ci/test-e2e-full-stack.sh starts the API on port 8080 first. Each journey makes its own temporary users and deletes them, and
// the journeys share one database, so they run one after the other.
const port = 3000;

export default defineConfig({
  testDir: "./e2e/full-stack",
  globalSetup: "./e2e/clerk.global-setup.ts",
  fullyParallel: false,
  workers: 1,
  retries: 0,
  // A journey signs in two people and waits for the API's worker, so it takes longer than a page test.
  timeout: 120_000,
  webServer: {
    command: `pnpm start --port ${port}`,
    url: `http://localhost:${port}/sign-in`,
    reuseExistingServer: false,
    timeout: 120_000,
  },
  use: {
    ...devices["Desktop Chrome"],
    baseURL: `http://localhost:${port}`,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    video: "retain-on-failure",
  },
});
