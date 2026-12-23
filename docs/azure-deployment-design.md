# Proposed Azure deployment design (not implemented)

This is a conceptual design only. No Azure resources have been created and no cloud cost has been incurred.

```mermaid
flowchart LR
  ACR[Azure Container Registry] --> ACA[Azure Container Apps]
  User --> ACA
  ACA --> SQL[Azure SQL]
  ACA --> KV[Key Vault]
  ACA --> AI[Application Insights]
  Actions[GitHub Actions OIDC] --> ACR
  Actions --> ACA
```

A production evaluation could host the gateway, frontend, and services in Azure Container Apps; use Azure SQL with separate databases/users for Loan and Integration ownership; store credentials/certificates in Key Vault and reference them through managed identity; send traces/logs to Application Insights; and publish signed images to Azure Container Registry. GitHub Actions could use OIDC rather than long-lived cloud secrets after environments and approvals are designed.

Before implementation, validate private networking, ingress boundaries, TLS, database migration rollout, backup retention, secret rotation, managed identity access, alerting, scaling, cost, data residency, auth, and recovery objectives. Do not treat this diagram as a production-ready deployment plan.
