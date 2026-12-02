# Platform

The provider's app of the multi-tenant SaaS starter template: the system admins sign in. On screen it is "Platform". Today it holds Organisations, its start page, and Settings > Preferences; the sections Users and Activity come in later steps. The browser calls the API only through the app's own BFF route.

- [AGENTS.md](AGENTS.md): what differs in this app. [docs/frontend/AGENTS.md](../../docs/frontend/AGENTS.md) and [docs/frontend/ARCHITECTURE.md](../../docs/frontend/ARCHITECTURE.md) hold the rules of both apps.
- [.env.example](.env.example): every environment variable. `src/env.ts` checks them at start.

Run from the repository root:

```sh
pnpm --filter @repo/platform dev        # http://localhost:3001; needs the API (apps/api/docs/local-run.md)
pnpm --filter @repo/platform test       # Vitest: components, the BFF, the architecture rules
pnpm --filter @repo/platform test:e2e   # Playwright with Clerk's test mode and axe
pnpm --filter @repo/platform build
```

## Packages and licenses

| Package | Use | License |
| --- | --- | --- |
| `next`, `react`, `react-dom` | The app | MIT |
| `@clerk/nextjs`, `@clerk/ui` | Sign-in and the session token that the BFF sends | MIT |
| `@repo/api-client`, `@repo/ui` | The generated client and the components | The repository's own |
| `@tanstack/react-query` | Server data in the browser (F8) | MIT |
| `next-intl` | Messages and the locale (F13) | MIT |
| `nuqs` | Filters, tabs, paging and sort in the URL (F9) | MIT |
| `react-hook-form`, `@hookform/resolvers` | The create and the lifecycle dialogs of Organisations, with the generated Zod schemas (F11) | MIT |
| `next-themes` | Light, dark and system (F24) | MIT |
| `@fontsource-variable/instrument-sans`, `@fontsource-variable/jetbrains-mono`, `@fontsource-variable/noto-sans-arabic` | The design's fonts. `next/font/local` loads their variable files, and the app serves them from its own origin (F19) | OFL-1.1 |
| `@sentry/nextjs` | Error tracking: the errors of the browser and the server go to Better Stack, and the build uploads the source maps (F55). It brings `sentry`, the uploader, which runs in the build only | MIT; `sentry` is FSL-1.1-Apache-2.0, allowed by name in `.github/dependency-review-config.yml` (F38) |
| `@opentelemetry/api`, `@opentelemetry/sdk-trace`, `@opentelemetry/context-async-hooks`, `@opentelemetry/core`, `@opentelemetry/resources` | The server's traces: the tracer provider, the context manager and the W3C Trace Context propagator that `src/tracing/` registers (F67) | Apache-2.0 |
| `@opentelemetry/exporter-trace-otlp-proto` | Sends the server's spans over OTLP, HTTP and protobuf (F67) | Apache-2.0 |
| `zod` | `src/env.ts` and the Zod error map (F7, F12) | MIT |
| `vitest`, `jsdom`, `@vitejs/plugin-react`, `vite-tsconfig-paths` | The unit tests (development only) | MIT |
| `@testing-library/react`, `@testing-library/dom`, `@testing-library/user-event`, `@testing-library/jest-dom` | The component tests (development only) | MIT |
| `msw` | The API in the unit tests (development only) | MIT |
| `otpauth` | The browser test of the two-step screens computes the authenticator app's code (development only) | MIT |
| `@playwright/test`, `@clerk/testing` | The browser tests (development only) | Apache-2.0, MIT |
| `@axe-core/playwright` | WCAG 2.2 AA in the browser tests (development only, F37) | MPL-2.0, allowed by name in `.github/dependency-review-config.yml` |
| `tailwindcss`, `@tailwindcss/postcss`, `typescript`, `@types/*` | The build (development only) | MIT, Apache-2.0 |
