import { defineConfig, devices } from "@playwright/test";

// Playwright with Clerk's test mode (F35). The setup project makes a temporary user, signs in once through our sign-in page and
// keeps the session; the page tests reuse it, and the teardown deletes the user. The signed-out tests send the user a code, so
// they wait for the setup too. Each page test also runs axe (F37).
const port = Number(process.env.E2E_PORT ?? 3000);

export default defineConfig({
  testDir: "./e2e",
  globalSetup: "./e2e/clerk.global-setup.ts",
  fullyParallel: true,
  retries: 0,
  webServer: {
    command: process.env.CI
      ? `pnpm start --port ${port}`
      : `pnpm dev --port ${port}`,
    url: `http://localhost:${port}/sign-in`,
    // The dev server leaves out Next.js's indicator, which covers the foot of the sidebar (next.config.ts). E2E_PSEUDO_LOCALE
    // turns on the test locale (src/i18n/request.ts). A server that is already running keeps its own settings.
    env: { E2E_DEV_SERVER: "1", E2E_PSEUDO_LOCALE: "1" },
    reuseExistingServer: !process.env.CI,
    timeout: 120_000,
  },
  // A failed test keeps its trace, a screenshot and a video. The HTML report holds them, and CI keeps the report of a failed run
  // (the artifact playwright-report of the e2e job).
  use: {
    baseURL: `http://localhost:${port}`,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    video: "retain-on-failure",
  },
  projects: [
    {
      name: "setup",
      testMatch: /global\.setup\.ts/,
      teardown: "teardown",
    },
    { name: "teardown", testMatch: /global\.teardown\.ts/ },
    {
      name: "signed-out",
      testMatch: /sign-in\.spec\.ts/,
      dependencies: ["setup"],
      use: { ...devices["Desktop Chrome"] },
    },
    {
      name: "signed-in",
      // The full-stack journeys run with their own configuration (playwright.full-stack.config.ts).
      testIgnore: [
        /(global\.setup|global\.teardown|sign-in\.spec)\.ts/,
        /full-stack\//,
      ],
      dependencies: ["setup"],
      use: {
        ...devices["Desktop Chrome"],
        storageState: "playwright/.clerk/user.json",
      },
    },
  ],
});
