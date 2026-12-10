\# Day 4 — Serilog with Correlation IDs



\## Serilog setup (Program.cs)



```csharp

builder.Logging.ClearProviders();



builder.Host.UseSerilog((context, services, configuration) =>

&#x20;   configuration

&#x20;       .ReadFrom.Configuration(context.Configuration)

&#x20;       .ReadFrom.Services(services)

&#x20;       .Enrich.FromLogContext());

```



\## Request correlation middleware



```csharp

app.Use(async (context, next) =>

{

&#x20;   using (LogContext.PushProperty("TraceId", context.TraceIdentifier))

&#x20;   {

&#x20;       await next();

&#x20;   }

});



app.UseSerilogRequestLogging();

```



\## Configuration



\- Default log level: Information.

\- Microsoft.AspNetCore: Warning.

\- Microsoft.EntityFrameworkCore: Warning by default.

\- SerilogApi: Information.

\- Console output includes TraceId.

\- Development overrides EF Core database command logging to Debug.



\## Five correlated log lines — GET /logging-demo



```text

\[18:38:42 INF] \[TraceId: 10f2c993b390a4fc82460f70fcd0b75e] Started logging demo for user demo-user

\[18:38:42 INF] \[TraceId: 10f2c993b390a4fc82460f70fcd0b75e] Preparing quote d3f4ac5c-edb9-4419-b7e9-62ae4e72de0f for user demo-user

\[18:38:42 INF] \[TraceId: 10f2c993b390a4fc82460f70fcd0b75e] Validating quote d3f4ac5c-edb9-4419-b7e9-62ae4e72de0f

\[18:38:42 INF] \[TraceId: 10f2c993b390a4fc82460f70fcd0b75e] Created quote d3f4ac5c-edb9-4419-b7e9-62ae4e72de0f for user demo-user

\[18:38:42 INF] \[TraceId: 10f2c993b390a4fc82460f70fcd0b75e] HTTP GET /logging-demo responded 200 in 28.1516 ms

```



\## Verification



\- GET /logging-demo returned HTTP 200.

\- Five request log lines shared the same TraceId.

\- SerilogApi vulnerability check: no vulnerable packages.

\- Full Day4 solution tests: 169 passed, 0 failed, 0 skipped.



\## What I learned



Structured logging records named properties instead of embedding values in interpolated strings. LogContext allows logs from the same request to share a correlation ID.



\## What could break



Incorrect middleware ordering can cause logs to miss the correlation ID. Incorrect minimum-level overrides can hide useful diagnostics or create excessive framework logging.
