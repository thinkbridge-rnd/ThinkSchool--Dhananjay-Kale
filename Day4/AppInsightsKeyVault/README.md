# Day 4 — Azure Application Insights

## 1. Application Insights Connection Setup

The Quotes API uses Azure Monitor OpenTelemetry to send telemetry to Application Insights.

The connection string is stored in Azure Key Vault under the secret name AppInsightsConnectionString.

Key Vault configuration:
- Reads the vault URI from KeyVault:VaultUri.
- Uses DefaultAzureCredential.
- Loads the AppInsightsConnectionString secret.

Azure Monitor is configured using AddOpenTelemetry() and UseAzureMonitor() in Program.cs.

## 2. KQL Query — Slowest 10 Requests in the Last Hour

    requests
    | where timestamp > ago(1h)
    | top 10 by duration desc
    | project timestamp, name, url, duration, resultCode, success

The query sorts requests by duration in descending order and returns the ten slowest requests recorded during the last hour.

## Source Files

- QuotesApi/Program.cs — Application Insights and Key Vault configuration.
- QuotesApi/QuotesApi.csproj — Azure Monitor package reference.
