# Day 4 — OpenTelemetry Tracing Evidence

## Implementation
- Configured OpenTelemetry tracing in OpenTelemetryApi.
- Added ASP.NET Core, Entity Framework Core, and HttpClient instrumentation.
- Configured the OTLP exporter to send traces to Jaeger.
- Added a custom ActivitySource span named `compute-recommendations`.
- Added the `user.id` tag to the custom activity.
- Added Serilog TraceId and SpanId enrichment for log correlation.

## Jaeger Verification
- Service: OpenTelemetryApi
- Endpoint: GET /recommendations/{userId}
- HTTP status: 200
- Total spans: 4
- Trace depth: 3

Observed operations:
1. ASP.NET Core incoming request.
2. `compute-recommendations` custom activity.
3. SQLite / EF Core database operation.
4. Outbound HTTP GET request.

## Evidence
Screenshot: `OpenTelemetryJaegerTrace.png`

The Jaeger trace confirms that the incoming request, custom activity, database operation, and outbound HTTP operation are captured in the same trace.
