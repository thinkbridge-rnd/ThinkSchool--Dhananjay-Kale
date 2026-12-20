# Day 4: OpenTelemetry Distributed Tracing in QuotesApi (Improved Submission)

This replaces the standalone `Day4/OpenTelemetryApi` demo as the Day 4 tracing deliverable. The demo and its evidence (`OpenTelemetryEvidence.md`, screenshots) are kept unchanged for history.
Tracing now lives inside the existing **`Day2-JWT-Auth/QuotesApi`**. It reuses the same host, DI, Serilog, EF Core + migrations, JWT auth and exception handler.

Raw evidence files are in [`OpenTelemetryQuotesApi/`](OpenTelemetryQuotesApi/):

| File | What it is |
|---|---|
| `jaeger-traces-api-export.json` | Unedited export from Jaeger's query API (`/api/traces?service=QuotesApi`) |
| `jaeger-trace-trees.txt` | The same 13 traces as parent/child trees |
| `quotesapi-console-log.txt` | Full Serilog console output of the same run (local temp path redacted) |
| `http-requests-and-responses.txt` | The curl requests and the responses they got (annotations for the two unlabeled responses were appended during the final review) |
| `test-results-quotesapi-tests.txt` | Per-test results of the QuotesApi.Tests run, plus the other suites |

All of these were produced on 2026-12-20 on the developer machine (.NET SDK 11.0.101, Docker Desktop, `jaegertracing/all-in-one:1.76.0`).

---

## 1. What was implemented

| Area | Implementation (all under `Day2-JWT-Auth/`) |
|---|---|
| Registration | `QuotesApi/Infrastructure/TelemetryExtensions.cs`, `builder.AddOpenTelemetryTracing()` (one added line in `Program.cs`) |
| Resource | `service.name` (config, default `QuotesApi`), `service.version` (assembly informational version), `deployment.environment.name`, auto `service.instance.id` |
| Incoming HTTP | `AddAspNetCoreInstrumentation`, `/openapi` filtered out, `RecordException = false` |
| Database | `AddEntityFrameworkCoreInstrumentation`: parameterised SQL only; parameter-value capture stays off (default) |
| Outbound HTTP | `AddHttpClientInstrumentation` (QuotesApi itself makes no outbound calls today; covered by a test with a real local downstream server) |
| Custom spans | `QuotesApi/Diagnostics/QuotesApiTelemetry.cs`: one `ActivitySource("QuotesApi")`. `QuotesApi/Diagnostics/TracingRepositories.cs`: `TracingQuoteRepository`/`TracingCollectionRepository` decorators registered over the existing repositories, so endpoint and business code is untouched |
| Error reporting | `ActivityStatusExtensions.MarkSucceeded/MarkFailed`: `Ok` / `Error` status, `Activity.AddException` with a redacted message, `error.type`, cancellation as `error.type=cancelled`, downstream `HttpRequestException` status code |
| OTLP config | `OpenTelemetry:Otlp:Endpoint` / `:Protocol` in configuration, env-overridable, with fallback to the standard `OTEL_EXPORTER_OTLP_*` variables. Nothing is hardcoded in code |
| Log correlation | Existing Serilog config. Serilog 4 stamps `TraceId`/`SpanId` from `Activity.Current`, and `{SpanId}` was added to the console template |
| Jaeger | `Day2-JWT-Auth/docker-compose.jaeger.yml` (new file; no other compose file existed in the repo) |
| Tests | `QuotesApi.Tests/Tracing/` (33 tests, in-memory span capture plus a local fake OTLP receiver; no Jaeger needed) |

## 2. How Serilog and OpenTelemetry share the TraceId

1. ASP.NET Core starts an `Activity` per request. The OpenTelemetry `TracerProvider` listens to it, samples it and exports it, so its TraceId *is* the Jaeger trace id.
2. Custom spans (`quotes.create`, …) and EF Core spans are children of that activity. While they run, `Activity.Current` is the child.
3. Serilog 4 copies `Activity.Current.TraceId`/`SpanId` onto every `LogEvent`. The existing `appsettings.json` console template prints `[TraceId: {TraceId}] [SpanId: {SpanId}]`. No custom enricher or duplicate logging configuration was added.
4. `CorrelationId` (`HttpContext.TraceIdentifier`, from the earlier Serilog task) is unchanged and still logged next to it.

## 3. Configuration

| Key | Env var | Default / behaviour |
|---|---|---|
| `OpenTelemetry:ServiceName` | `OpenTelemetry__ServiceName` | `QuotesApi` |
| `OpenTelemetry:Otlp:Endpoint` | `OpenTelemetry__Otlp__Endpoint`, fallback `OTEL_EXPORTER_OTLP_ENDPOINT` | empty: no export, spans still created, `Information` log at startup |
| `OpenTelemetry:Otlp:Protocol` | `OpenTelemetry__Otlp__Protocol`, fallback `OTEL_EXPORTER_OTLP_PROTOCOL` | `grpc`; `http/protobuf` appends `/v1/traces` to a base URL |

- If the endpoint or protocol is invalid, the app still starts with export disabled, and a `Warning` log names the reason (not the value).
- The startup log shows only scheme, host and port of the endpoint, never `user:password@` user info.
- Sampling uses the SDK default, `ParentBased(AlwaysOn)`: every request is recorded unless an incoming `traceparent` says not sampled.
- The `http`/`https` launch profiles set `OpenTelemetry__Otlp__Endpoint=http://localhost:4317` for local Jaeger. Automated tests do not use launch profiles, so they never try to export.

## 4. Running it

```powershell
cd Day2-JWT-Auth
docker compose -f docker-compose.jaeger.yml up -d          # Jaeger UI http://localhost:16686
dotnet run --project QuotesApi --launch-profile http        # http://localhost:5029, exports to localhost:4317
```

Requests used for the evidence (`http-requests-and-responses.txt`):

```bash
curl http://localhost:5029/api/quotes?page=1&size=5                                    # 200
curl -X POST http://localhost:5029/api/quotes -H "Content-Type: application/json" -d '{"author":"Anon","text":"..."}'   # 401
TOKEN=$(curl -s -H "Content-Type: application/json" -d '{"email":"<seed user>","password":"<seed password>"}' http://localhost:5029/api/auth/login | jq -r .access_token)
curl -X POST http://localhost:5029/api/quotes -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" -d '{"author":"Grace Hopper","text":"..."}'   # 201
curl http://localhost:5029/api/quotes/999                                              # 404
curl -X POST http://localhost:5029/api/collections -H "Authorization: Bearer $TOKEN" -d '{"name":"runtime demo"}' -H "Content-Type: application/json"   # 201
```

Inspect: open http://localhost:16686, pick service **QuotesApi**, then **Find Traces**. Or use the query API: `curl "http://localhost:16686/api/traces?service=QuotesApi&limit=100"`.

For the recorded run the API used a throwaway SQLite file (migrations applied by the normal `MigrateAsync` startup path), with demo JWT/seed-user values passed as environment variables.

## 5. Runtime evidence

### 5.1 Startup

```
[14:19:06 INF] [CorrelationId: ] [TraceId: ] [SpanId: ] QuotesApi.Infrastructure.TracingStartupLogger: OpenTelemetry tracing: exporting spans via OTLP Grpc to http://localhost:4317
```

Jaeger `/api/services` returned `{"data":["QuotesApi"], ...}`. 13 traces were exported (one per HTTP request, including a readiness poll).

### 5.2 Nested spans in Jaeger: authenticated `POST /api/quotes` (201)

```
TraceId 72caafdf603989431e88e7fb8db667c4  POST /api/quotes/  http=201
  - POST /api/quotes/  SpanId=29205c38792af15b  span.kind=server
    - quotes.create  SpanId=c38744aff1713ad5  span.kind=internal quotes.operation=create quotes.result=created quotes.quote_id=1 otel.status_code=OK
      - main  SpanId=fdf62ea5f724de64  span.kind=client db.system=sqlite
```

The same pattern was recorded for `GET /api/quotes` (server, then `quotes.get_page`, then 2 EF spans), `GET /api/quotes/{id}` (404, `quotes.result=not_found`), `POST /api/collections` (`collections.add`) and `POST /api/collections/{id}/items` (`collections.get_by_id` + `collections.update`). See `jaeger-trace-trees.txt`.

### 5.3 The same TraceId and SpanIds in Serilog logs

From `quotesapi-console-log.txt` (Information lines for this request):

```
[14:19:20 INF] [CorrelationId: 0HNQUEODKGD2E:00000001] [TraceId: 72caafdf603989431e88e7fb8db667c4] [SpanId: 29205c38792af15b] QuotesApi.Middleware.CorrelationIdLoggingMiddleware: Handling POST /api/quotes
[14:19:20 INF] [CorrelationId: 0HNQUEODKGD2E:00000001] [TraceId: 72caafdf603989431e88e7fb8db667c4] [SpanId: 29205c38792af15b] QuotesApi.Endpoints.CreateQuote: Received create-quote request
[14:19:20 INF] [CorrelationId: 0HNQUEODKGD2E:00000001] [TraceId: 72caafdf603989431e88e7fb8db667c4] [SpanId: 29205c38792af15b] QuotesApi.Endpoints.CreateQuote: Quote passed domain validation
[14:19:20 INF] [CorrelationId: 0HNQUEODKGD2E:00000001] [TraceId: 72caafdf603989431e88e7fb8db667c4] [SpanId: fdf62ea5f724de64] Microsoft.EntityFrameworkCore.Database.Command: Executed DbCommand (0ms) ...
[14:19:20 INF] [CorrelationId: 0HNQUEODKGD2E:00000001] [TraceId: 72caafdf603989431e88e7fb8db667c4] [SpanId: c38744aff1713ad5] QuotesApi.Repositories.QuoteRepository: Created quote 1 by Grace Hopper
[14:19:20 INF] [CorrelationId: 0HNQUEODKGD2E:00000001] [TraceId: 72caafdf603989431e88e7fb8db667c4] [SpanId: 29205c38792af15b] QuotesApi.Endpoints.CreateQuote: Quote 1 created
[14:19:20 INF] [CorrelationId: 0HNQUEODKGD2E:00000001] [TraceId: 72caafdf603989431e88e7fb8db667c4] [SpanId: 29205c38792af15b] Serilog.AspNetCore.RequestLoggingMiddleware: HTTP POST /api/quotes responded 201 in 59.8820 ms
```

| Log source | Log SpanId | Jaeger span |
|---|---|---|
| middleware / endpoint / request log | `29205c38792af15b` | `POST /api/quotes/` (server) |
| `QuoteRepository` ("Created quote …") | `c38744aff1713ad5` | `quotes.create` (custom) |
| EF Core "Executed DbCommand" | `fdf62ea5f724de64` | `main` (EF Core client span) |

The TraceId `72caafdf603989431e88e7fb8db667c4` is identical in every log line and in Jaeger.

### 5.4 Error handling: real database failure (500)

A separate process held an exclusive lock on the SQLite file and an authenticated `POST /api/quotes` was sent. After SQLite's 30 s busy timeout, EF Core threw `DbUpdateException` (inner `SqliteException: database is locked`). No code or test double was involved. The client got the existing ProblemDetails 500 response.

Jaeger:

```
TraceId d9caf07e901a88e1a988bdb61a57039b  POST /api/quotes/  http=500 status=ERROR
  - POST /api/quotes/  SpanId=83efaed513780e02  span.kind=server error.type=500 otel.status_code=ERROR
    - quotes.create  SpanId=50a14209003bef69  span.kind=internal quotes.operation=create quotes.result=error error.type=Microsoft.EntityFrameworkCore.DbUpdateException otel.status_code=ERROR otel.status_description=DbUpdateException
        event: event=exception, exception.message=DbUpdateException occurred (message redacted)., exception.type=Microsoft.EntityFrameworkCore.DbUpdateException
      - main  SpanId=b8daa901ff9b1e15  span.kind=client error.type=Microsoft.Data.Sqlite.SqliteException otel.status_code=ERROR db.system=sqlite
```

Logs (same TraceId, SpanId of the failing span):

```
[14:20:58 ERR] [...] [TraceId: d9caf07e901a88e1a988bdb61a57039b] [SpanId: b8daa901ff9b1e15] Microsoft.EntityFrameworkCore.Database.Command: Failed executing DbCommand (30,101ms) ...
[14:20:58 ERR] [...] [TraceId: d9caf07e901a88e1a988bdb61a57039b] [SpanId: 50a14209003bef69] Microsoft.EntityFrameworkCore.Update: An exception occurred in the database while saving changes ...
[14:20:58 ERR] [...] [TraceId: d9caf07e901a88e1a988bdb61a57039b] [SpanId: 83efaed513780e02] QuotesApi.Middleware.ApiExceptionHandler: Unhandled exception for /api/quotes
[14:20:58 ERR] [...] [TraceId: d9caf07e901a88e1a988bdb61a57039b] [SpanId: 83efaed513780e02] Serilog.AspNetCore.RequestLoggingMiddleware: HTTP POST /api/quotes responded 500 in 30114.1875 ms
```

So the full exception detail is available in logs, and the trace links to it by TraceId without carrying the message itself.

A first lock attempt is also in the export. In it, login was sent while the database was already locked, so it failed (trace `1d71dc4e…`: `POST /api/auth/login` 500, EF span `SqliteException`). The following `POST /api/quotes` therefore had no token and got 401 (trace `a6a9d790…`). Its ProblemDetails body contained `"traceId":"00-a6a9d790a1f7e14d7d56e23cc382441a-823a77fad0cacb39-03"`, the same TraceId and server SpanId as in Jaeger.

### 5.5 Authentication still enforced (and traced)

| Request | Result | Trace |
|---|---|---|
| `POST /api/quotes`, no token | 401 | single server span, no `quotes.*` span (repository never reached) |
| `POST /api/quotes`, malformed token | 401 | same |
| `POST /api/quotes`, valid token | 201 | server, then `quotes.create`, then EF |

### 5.6 Sensitive-data check on the exported traces

These strings were searched for in `jaeger-traces-api-export.json`: the demo password, the seed e-mail, the quote author `Grace Hopper`, `eyJ` (JWT prefix) and `database is locked`. **0 matches.** The exported attribute keys are listed in the JSON. Query strings appear as `url.query=?page=Redacted&size=Redacted`, and `db.statement` holds parameterised SQL (`VALUES (@p0, …)`). No `user.id`/`enduser.id`/owner id or authorization header attribute exists.

## 6. Automated tests

Location: `Day2-JWT-Auth/QuotesApi.Tests/Tracing/`. They use the existing xUnit + `WebApplicationFactory` infrastructure (`CustomWebApplicationFactory`, `AuthTestHelpers`, `InMemoryLogSink`). Spans are captured by a processor added to the app's **real** TracerProvider. No Jaeger, collector or new NuGet package is needed.

| Requirement | Tests |
|---|---|
| Registration | `Registration_TracerProviderAndDecoratedRepositoriesAreResolvable` |
| Missing / invalid / valid OTLP config | `MissingOtlpEndpoint_AppStarts_ExportDisabled_SpansStillCreated`, `InvalidOtlpEndpoint_AppStillStartsAndServes_WarningLogged` ×2, `ConfiguredOtlpEndpoint_EnablesExport_FromConfigurationNotCode`, `EndpointWithUserInfo_IsNeverLogged_WithCredentials`, 12 `Resolve_*` unit cases |
| Spans really leave the process via OTLP | `ConfiguredHttpProtobufEndpoint_ActuallyExportsTheRequestTrace_ToOtlpReceiver`: a local fake OTLP/HTTP receiver gets `application/x-protobuf` on `/v1/traces` containing the request's TraceId bytes |
| Incoming HTTP + custom + EF nesting | `GetQuotes_ProducesServerSpan_WithCustomChild_AndEfCoreGrandchildren`, `AuthenticatedCreate_ProducesCreateSpan_WithQuoteId_AndNoSensitiveTags`, `CollectionsEndpoint_WithValidScope_StillWorks_AndIsTraced` |
| Serilog TraceId/SpanId correlation | `SerilogEvents_CarrySameTraceIdAsExportedServerSpan_AndSpanIdOfEnclosingSpan`, `TwoRequests_HaveDistinctTraceIds_InSpansAndLogs` |
| Error status + exception recording | `DatabaseFailure_CustomSpanIsError_WithRedactedExceptionEvent_ServerSpanIs500`, `Decorator_Failure_RethrowsSameException_AndSetsErrorStatus`, `Decorator_Success_SetsOkStatusAndResult` |
| Cancellation | `Decorator_Cancellation_IsRecordedAsCancelledError_AndRethrown` |
| HttpClient + downstream failure + context propagation | `OutboundHttpClient_IsTraced_PropagatesContext_AndDownstreamFailureMarksCustomSpanError`, `MarkFailed_DownstreamHttpFailure_RecordsStatusCode_NotMessage` |
| Auth unchanged | `UnauthenticatedWrite_Still401_TracedWithoutReachingRepository`, `TokenWithoutRequiredScope_Still403_TracedWithoutReachingRepository` |

Results (see `test-results-quotesapi-tests.txt`):

| Command | Result |
|---|---|
| `dotnet test Day2-JWT-Auth/QuotesApi.Tests` | **149 passed, 0 failed** (116 existing + 33 new) |
| `dotnet test Day2-JWT-Auth/Quotes.Tests.Unit` | 46 passed, 0 failed |
| `dotnet test Day2-JWT-Auth/Tests.Domain` | 48 passed, 0 failed |
| `dotnet test Day2-JWT-Auth/Quotes.Tests.Integration` (SQL Server, Testcontainers) | 21 passed, 0 failed |
| `dotnet build Day4/ThinkSchool.sln -c Release` | Build succeeded, 0 errors; none of the build warnings is in the new files |
| `dotnet test Day4/ThinkSchool.sln -c Release` (what `ci.yml` runs) | all 5 test projects passed |

### Final review: checks that the tests are not vacuous

Each of these production changes was applied temporarily, then reverted (files restored byte-for-byte). Each made its targeted test fail:

| Temporary break | Test that failed |
|---|---|
| OTLP exporter not added | `ConfiguredHttpProtobufEndpoint_ActuallyExportsTheRequestTrace_ToOtlpReceiver` |
| endpoint logged with `GetLeftPart(Authority)` (keeps user info) | `EndpointWithUserInfo_IsNeverLogged_WithCredentials` |
| HttpClient instrumentation removed | `OutboundHttpClient_IsTraced_PropagatesContext_AndDownstreamFailureMarksCustomSpanError` |
| EF Core instrumentation removed | `GetQuotes_ProducesServerSpan_WithCustomChild_AndEfCoreGrandchildren` |
| repository decorators not registered | `AuthenticatedCreate_ProducesCreateSpan_WithQuoteId_AndNoSensitiveTags` |

The tests were also run with `OTEL_EXPORTER_OTLP_ENDPOINT` set on the machine, and they stay isolated. Without the test host's blanking of that variable, `MissingOtlpEndpoint_…` fails, which is why the blanking was added.

## 7. Known limitations

- QuotesApi has no outbound HTTP calls, so no HttpClient spans appear in the Jaeger run. The instrumentation is registered and proven by a test against a real local Kestrel server, including W3C context propagation and a 503 failure.
- No Jaeger UI screenshot was captured in this run. The Jaeger query-API JSON export is the trace evidence. To add a screenshot: start Jaeger and the API as in section 4, send a request, open http://localhost:16686, then **QuotesApi**, **Find Traces**.
- Jaeger all-in-one stores traces in memory only, so they are lost when the container stops. The compose file uses `restart: unless-stopped`, so the container comes back with Docker until `docker compose ... down`.
- Every `OperationCanceledException`, including `TaskCanceledException` raised by a timeout, is reported as `error.type=cancelled`. The span helper cannot tell a client abort from a timeout.
- Sampling is not configurable through `appsettings`; the SDK default `ParentBased(AlwaysOn)` is used. Incoming `traceparent` headers are honoured, as is standard, so a caller can set the TraceId that appears in logs.
- The runtime run (sections 5.1 to 5.6) was recorded before two final-review fixes: endpoint user-info redaction in the startup log, and test isolation from `OTEL_*` variables. Neither changes span or log content for the endpoint used in the run (`http://localhost:4317`). Both fixes are covered by the automated tests above.
- `OpenTelemetry.Instrumentation.EntityFrameworkCore` is a pre-release package (1.21.0-beta.2, the same version the earlier Day 4 project used). EF spans use the older `db.statement`/`db.system` attribute names.
- The pre-existing `QuoteRepository` log "Created quote {QuoteId} by {Author}" writes the author name to logs (not to spans). It was left unchanged because it belongs to the existing Day 2/Day 4 Serilog work.
- Observed but out of scope: the SQLite schema accepts collection items for non-existent quote ids (request 7 returned 200). This is existing behaviour and was not changed.
