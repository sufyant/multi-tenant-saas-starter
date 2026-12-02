import {
  type Attributes,
  context,
  propagation,
  type SpanStatus,
  trace,
} from "@opentelemetry/api";
import { AsyncLocalStorageContextManager } from "@opentelemetry/context-async-hooks";
import { W3CTraceContextPropagator } from "@opentelemetry/core";
import { OTLPTraceExporter } from "@opentelemetry/exporter-trace-otlp-proto";
import { resourceFromAttributes } from "@opentelemetry/resources";
import {
  AlwaysOnSampler,
  BatchSpanProcessor,
  ParentBasedSampler,
  type ReadableSpan,
  type SpanProcessor,
  TracerProvider,
} from "@opentelemetry/sdk-trace";
import { scrubText } from "@/error-tracking/privacy";

const scrubValues = (values: Attributes) => {
  for (const [name, value] of Object.entries(values))
    if (typeof value === "string") values[name] = scrubText(value);
};

// Every text of a span loses its email addresses, the invitation's code and Clerk's query values before the exporter sends it, with
// the filter of error tracking (F55): its name, its values, its events' values and its status message. Next.js names a fetch's span
// after its URL, and writes a request's path and query, and a fetch's URL, as values. A span cannot change after it ends through its
// methods, but its fields are plain, and the processors after this one read them.
const scrubbing: SpanProcessor = {
  onStart: () => {},
  onEnd: (span: ReadableSpan) => {
    const fields = span as { name: string; status: SpanStatus };
    fields.name = scrubText(span.name);
    scrubValues(span.attributes);
    for (const event of span.events)
      if (event.attributes) scrubValues(event.attributes);
    if (span.status.message)
      fields.status = {
        ...span.status,
        message: scrubText(span.status.message),
      };
  },
  forceFlush: async () => {},
  shutdown: async () => {},
};

/**
 * Starts the app's traces (F67): Next.js's spans of the server go over OTLP to the endpoint of `OTEL_EXPORTER_OTLP_ENDPOINT`, with the
 * headers of `OTEL_EXPORTER_OTLP_HEADERS`, as the API's do. instrumentation.ts calls it once, only with an endpoint. Every trace that
 * starts here is kept, and a caller's `traceparent` keeps its own decision, as the API's sampler does.
 */
export function startTracing(serviceName: string): TracerProvider {
  const provider = new TracerProvider({
    resource: resourceFromAttributes({ "service.name": serviceName }),
    sampler: new ParentBasedSampler({ root: new AlwaysOnSampler() }),
    spanProcessors: [
      scrubbing,
      new BatchSpanProcessor({ exporter: new OTLPTraceExporter() }),
    ],
  });
  context.setGlobalContextManager(
    new AsyncLocalStorageContextManager().enable(),
  );
  propagation.setGlobalPropagator(new W3CTraceContextPropagator());
  trace.setGlobalTracerProvider(provider);
  return provider;
}
