# Day 5 — Verify in App Insights with Your First KQL

## Objective

Configure Azure Monitor OpenTelemetry for the Quotes API and verify that real application request telemetry is received in Azure Application Insights.

## Implementation

- Added the `Azure.Monitor.OpenTelemetry.AspNetCore` NuGet package.
- Configured OpenTelemetry using `AddOpenTelemetry().UseAzureMonitor()`.
- Connected the deployed Azure Container App to Application Insights using `APPLICATIONINSIGHTS_CONNECTION_STRING`.
- Deployed the updated Quotes API to Azure Container Apps.
- Generated requests against the deployed API endpoints.
- Verified that request telemetry was successfully ingested into Application Insights.

## KQL Query

The following query calculates request count, median latency (p50), and 99th-percentile latency (p99) for each endpoint over the last 30 minutes.

```kusto
requests
| where timestamp > ago(30m)
| summarize count(), p50=percentile(duration, 50), p99=percentile(duration, 99) by name
| order by p99 desc
```

The query is saved in:

`Queries/endpoint-performance.kql`

## Observed Results

| Endpoint | Request Count | p50 (ms) | p99 (ms) |
|---|---:|---:|---:|
| GET /api/quotes/ | 10 | 2.5776 | 551.9728 |
| GET / | 2 | 4.1055 | 200.4799 |

## Observation

The `GET /api/quotes/` endpoint surprised me. It had the highest p99 latency of approximately 551.97 ms, even though its median latency was only 2.58 ms.

This indicates that most requests were fast, but at least one request took considerably longer. Since the sample size is small, more requests would be needed to confirm whether this is a consistent performance issue.

## Reusable KQL Function

The performance query is intended to be saved as a reusable function in the Application Insights Logs workspace.

Function name: `EndpointPerformance`

## Screenshot Evidence

The KQL query and its actual Application Insights results are included in:

`Screenshots/endpoint-performance.png`