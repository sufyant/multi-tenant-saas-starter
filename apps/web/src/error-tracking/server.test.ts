import { createServer, type Server } from "node:http";
import type { AddressInfo } from "node:net";
import { SpanStatusCode, trace } from "@opentelemetry/api";
import { flush } from "@sentry/nextjs";
import { afterAll, beforeAll, expect, it, vi } from "vitest";
import { startTracing } from "@/tracing/server";
import { startServerErrorTracking } from "./server";

// Error tracking leaves the spans to the app's tracing (F55, F67). One fake receiver stands for both backends: the OTLP collector
// (POST /v1/traces) and the error tracker of the DSN (any other path). The test checks the whole way of a span: the app's tracing
// exports it, scrubbed, and the error tracker gets nothing.
type Received = { path: string; body: string };
const received: Received[] = [];
let server: Server;
let origin: string;

beforeAll(async () => {
  server = createServer((request, response) => {
    const chunks: Buffer[] = [];
    request.on("data", (chunk: Buffer) => chunks.push(chunk));
    request.on("end", () => {
      received.push({
        path: request.url ?? "",
        body: Buffer.concat(chunks).toString("latin1"),
      });
      response.writeHead(200).end();
    });
  });
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve));
  origin = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
});

afterAll(async () => {
  vi.unstubAllEnvs();
  await new Promise((resolve) => server.close(resolve));
});

it("StartTracing_ASpan_ReachesTheCollectorScrubbedAndNotTheErrorTracker", async () => {
  vi.stubEnv("OTEL_EXPORTER_OTLP_ENDPOINT", origin);
  // With a release, as in an image that CI built, the SDK would count each incoming request as a session.
  vi.stubEnv("SENTRY_RELEASE", "a1b2c3d");
  // The order of instrumentation.ts: the traces start, then error tracking, which must not take the tracer provider.
  const tracing = startTracing("test-app");
  startServerErrorTracking({
    dsn: `http://public@${origin.slice(7)}/1`,
    environment: "staging",
  });

  // Next.js names a fetch's span after its URL and writes the URL as a value too.
  const url =
    "https://web.example.test/invitations/accept?code=c0de42&email=ada%40example.com";
  trace.getTracer("test").startActiveSpan(`fetch GET ${url}`, (span) => {
    span.setAttribute("http.url", url);
    span.addEvent("redirect", { "http.url": url });
    span.setStatus({ code: SpanStatusCode.ERROR, message: `failed: ${url}` });
    span.end();
  });
  await tracing.shutdown();
  await flush(2000);

  const traces = received.filter(({ path }) => path === "/v1/traces");
  expect(traces).toHaveLength(1);
  expect(traces[0]?.body).toContain(
    "fetch GET https://web.example.test/invitations/accept?code=[token]&email=[email]",
  );
  expect(traces[0]?.body).toContain("test-app");
  expect(traces[0]?.body).not.toContain("c0de42");
  expect(traces[0]?.body).not.toContain("ada");
  expect(received.filter(({ path }) => path !== "/v1/traces")).toEqual([]);
});
