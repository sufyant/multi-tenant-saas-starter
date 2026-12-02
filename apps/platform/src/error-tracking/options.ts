import type { BrowserOptions, NodeOptions } from "@sentry/nextjs";
import { scrubBreadcrumb, scrubEvent } from "./privacy";

/** Where the events go: the DSN and the environment that the server reads at run time (F55). */
export type ErrorTracking = {
  dsn: string;
  environment: "staging" | "production";
};

// Errors only (F55): the integrations that catch an error, describe it or record a breadcrumb stay on. Each other default
// integration of the SDK is off, such as sessions, tracing, the list of modules and the local variables of a stack frame.
export const browserIntegrations = [
  "EventFilters",
  "FunctionToString",
  "BrowserApiErrors",
  "Breadcrumbs",
  "Console",
  "GlobalHandlers",
  "LinkedErrors",
  "Dedupe",
  "HttpContext",
  "NextjsClientStackFrameNormalization",
];

export const serverIntegrations = [
  "EventFilters",
  "FunctionToString",
  "LinkedErrors",
  "Dedupe",
  "RequestData",
  "NodeSystemError",
  "Console",
  "Http",
  "NodeFetch",
  "OnUncaughtException",
  "OnUnhandledRejection",
  "Context",
  "DistDirRewriteFrames",
];

const only =
  (names: readonly string[]) =>
  <T extends { name: string }>(integrations: T[]): T[] =>
    integrations.filter((integration) => names.includes(integration.name));

// The options of both runtimes: no personal data of any category, no report about the SDK itself, no traces (no
// tracesSampleRate), and one filter for what is not sent and one for privacy.
const common = ({ dsn, environment }: ErrorTracking) => ({
  dsn,
  environment,
  dataCollection: {
    userInfo: false,
    cookies: false,
    httpHeaders: false,
    httpBodies: [],
    urlQueryParams: false,
    graphQL: { document: false, variables: false },
    genAI: { inputs: false, outputs: false },
    mcp: { inputs: false, outputs: false },
    databaseQueryData: false,
    queues: false,
    stackFrameVariables: false,
    frameContextLines: 0,
  },
  sendClientReports: false,
  // The filter of what is not sent reads the API client and the sign-in's Clerk codes. It loads with the first event, so the code that
  // runs before React starts stays small.
  beforeSend: async (
    event: Parameters<NonNullable<BrowserOptions["beforeSend"]>>[0],
    hint: Parameters<NonNullable<BrowserOptions["beforeSend"]>>[1],
  ) => {
    const { isNotSent } = await import("./not-sent");
    return isNotSent(hint.originalException) ? null : scrubEvent(event);
  },
  beforeBreadcrumb: scrubBreadcrumb,
});

/** The browser SDK's options. */
export const browserOptions = (tracking: ErrorTracking): BrowserOptions => ({
  ...common(tracking),
  integrations: only(browserIntegrations),
});

// One integration of the server SDK, as its `integrations` function receives it.
type Integration = Parameters<
  Extract<NodeOptions["integrations"], (...args: never[]) => unknown>
>[0][number];

/**
 * The server SDK's options: server components, route handlers and the proxy, which runs on Node.js. `http` takes the place of the
 * default `Http` integration: server.ts gives it without sessions. This file also runs in the browser, which has no `httpIntegration`.
 */
export const serverOptions = (
  tracking: ErrorTracking,
  http?: Integration,
): NodeOptions => ({
  ...common(tracking),
  // The app's own tracer provider owns the spans (F67): the SDK registers none, so it neither takes Next.js's spans nor competes.
  enableOpenTelemetrySetup: false,
  integrations: (defaults) =>
    only(serverIntegrations)(defaults).map((integration) =>
      http && integration.name === "Http" ? http : integration,
    ),
});
