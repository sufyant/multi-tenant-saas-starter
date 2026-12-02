import { httpIntegration, init } from "@sentry/nextjs";
import { type ErrorTracking, serverOptions } from "./options";

/**
 * Starts the server SDK. instrumentation.ts calls it once, only with a DSN (F55). `Http` keeps its breadcrumbs without sessions: by
 * default it counts each incoming request as a session once the SDK knows a release, as in an image that CI built.
 */
export function startServerErrorTracking(tracking: ErrorTracking): void {
  init(serverOptions(tracking, httpIntegration({ sessions: false })));
}
