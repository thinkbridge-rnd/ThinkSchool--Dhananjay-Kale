# Day 5 — Deploy via Azure Developer CLI (`azd`)

## Overview

Deployed the Quotes API to Azure Container Apps using the Azure Developer CLI (`azd`).

This deployment uses:
- **Azure Developer CLI (`azd`)** — build, push, and deployment orchestration.
- **Azure Container Apps** — hosting the application.
- **Azure Container Registry (ACR)** — storing the container image.
- **Bicep** — infrastructure as code.
- **Azure Log Analytics** — application and container logging.

## Project Structure

```text
AzdDeployment/
├── QuotesApi/
├── azure.yaml
├── infra/
│   ├── main.bicep
│   ├── main.parameters.json
│   ├── resources.bicep
│   ├── abbreviations.json
│   └── modules/
│       └── fetch-container-image.bicep
└── README.md
```

## Azure Developer CLI Configuration

### azure.yaml

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/Azure/azure-dev/main/schemas/v1.0/azure.yaml.json

name: azd-deployment
metadata:
    template: azd-init@1.40.2
services:
    quotes-api:
        project: QuotesApi
        host: containerapp
        language: dotnet
resources:
    quotes-api:
        type: host.containerapp
        port: 8080
```

## Deployment

Initialized the project using `azd init`, selected **Use code in current directory**, and confirmed the setup.

Configured the Azure environment and deployed using:

```powershell
azd up
```

### Successful `azd up` Output

```text
Service     Status        Duration
──────────  ────────────  ──────────
● quotes-api  Done          27s

Endpoint: https://quotes-api.delightfulsea-a9d12f3f.centralindia.azurecontainerapps.io/

SUCCESS: Your application was provisioned and deployed to Azure in 2 minutes 45 seconds.

Provisioning: 2 minutes 20 seconds
Deploying:    27 seconds
```

## Live Application

**Azure Container Apps URL:**

https://quotes-api.delightfulsea-a9d12f3f.centralindia.azurecontainerapps.io/

**Health endpoint:**

https://quotes-api.delightfulsea-a9d12f3f.centralindia.azurecontainerapps.io/health

## Health Check Verification

Executed:

```powershell
curl.exe -i https://quotes-api.delightfulsea-a9d12f3f.centralindia.azurecontainerapps.io/health
```

### Response

```http
HTTP/1.1 200 OK
content-type: application/json; charset=utf-8
server: Kestrel
```

```json
{
  "status": "Healthy",
  "service": "QuotesApi"
}
```

**Result:** HTTP 200 OK — the deployed API is reachable and its health endpoint responds successfully.

## Infrastructure Notes

- The deployment uses Bicep templates to define Azure resources.
- The existing Container Apps Environment was reused because the subscription's regional environment quota was already reached.
- The SQLite database is configured at `/tmp/quotes.db` inside the container for this deployment. This is temporary storage and is not intended for persistent production data.

## GitHub

**Repository:** [Add ThinkBridge repository link]

**Pull Request:** [Add PR link after pushing to the ThinkBridge organization]

**Submission folder:** `Day5/AzdDeployment/`