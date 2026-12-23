# MortgageFlow

MortgageFlow is a fictional mortgage operations portfolio demo showing how a loan API, validation rules, asynchronous synchronization, a gateway, and a React UI fit together. Every borrower and loan in examples is fictional.

## Business problem and features

The demo captures mortgage loan applications, calculates basic payment/DTI/LTV values, validates configurable demonstration rules, records audit and outbox history, and asynchronously synchronizes accepted loan events to an educational mock loan-origination API. It demonstrates optimistic concurrency, idempotent job intake, retries, health checks, and a browser dashboard.

The “Encompass Plugin Simulator” and “Mock Encompass Developer Connect” are educational approximations. They do not use the proprietary Encompass SDK, real Developer Connect endpoints, credentials, or customer data.

## Architecture

```mermaid
flowchart LR
  Browser[React + TypeScript :5173] --> Gateway[YARP Gateway :5000]
  Gateway --> Loan[Loan Service :5001]
  Gateway --> Validation[Validation Service :5002]
  Gateway --> Integration[Integration Service :5003]
  Loan --> LoanDb[(SQL Server LoanDb)]
  Integration --> IntegrationDb[(SQL Server IntegrationDb)]
  Loan -->|transactional outbox HTTP delivery| Integration
  Integration -->|typed HTTP client| Mock[Mock Encompass :5004]
  Mock --> MockDb[(SQLite named volume)]
```

| Service | Host port | Data ownership |
|---|---:|---|
| React frontend | 5173 | Browser state only |
| YARP gateway | 5000 | No application data |
| Loan Service | 5001 | `LoanDb`: loans, borrowers, audits, outbox |
| Validation Service | 5002 | Stateless |
| Integration Service | 5003 | `IntegrationDb`: jobs, attempts, mappings |
| Mock Encompass | 5004 | SQLite demo external loans, borrowers, documents, idempotency |
| SQL Server | 1433 | `LoanDb` and `IntegrationDb` |

## Prerequisites and local setup

Install .NET 10 SDK, Node.js 24, Docker Desktop/Engine with Compose v2, and Git. Do not put credentials in source control. Copy `.env.example` to `.env` and set a local SQL Server password there. The app reads Compose environment variables; do not print or commit `.env`.

```sh
docker compose up -d --build
```

This starts local educational services and retains named database volumes across normal rebuilds. To stop containers without deleting data, use `docker compose down` (do not add `-v`). To run the frontend outside Docker, use `cd frontend && npm ci && npm run dev` and set `VITE_API_BASE_URL=http://localhost:5000` in a local ignored env file. The Docker frontend uses a same-origin proxy to the gateway.

Frontend: http://localhost:5173. Gateway health/info: `http://localhost:5000/health`, `/health/ready`, `/api/info`. Service Swagger is enabled only in Development; local Compose can expose each service on localhost ports above. The mock service is not proxied through the gateway.

## Tests and CI

```sh
dotnet restore MortgageFlow.sln
dotnet build MortgageFlow.sln
dotnet test MortgageFlow.sln
cd frontend
npm ci
npm run typecheck
npm run lint
npm test
npm run build
```

SQL Server-backed tests are opt-in and require isolated databases named with `PhaseF_Test` or ending `_CI`; use `LOANDB_TEST_CONNECTION` and `INTEGRATION_TEST_CONNECTION`. They never target the default demo databases by design. GitHub Actions runs build/unit tests, an ephemeral SQL Server job, frontend quality checks, Compose validation, and image builds. It does not deploy or publish images.

## Demonstration workflow

Follow [docs/demo-guide.md](docs/demo-guide.md): create a fictional loan, inspect audit and calculated values, exercise simulator FieldChange/BeforeCommit, then observe outbox publication, integration job attempts/mapping, and mock persistence after restarting only the mock container.

## Security and limitations

This is a localhost educational demo, not production-ready for public exposure. Management endpoints currently lack user authentication/authorization, local service traffic is HTTP, SQL Server uses local development transport settings, and Swagger/mock fault controls are intended only for local Development. Review [docs/security-and-limitations.md](docs/security-and-limitations.md) before exposure. Distributed delivery is at-least-once, not exactly-once. An external success followed by a local completion failure can cause redelivery; stable idempotency keys reduce duplicates, but the mock’s in-memory OAuth tokens expire and SQLite mock data is local-only. Loan deletion is not synchronized.

See [docs/architecture.md](docs/architecture.md), [docs/testing-guide.md](docs/testing-guide.md), [docs/interview-guide.md](docs/interview-guide.md), and the proposed, unimplemented [docs/azure-deployment-design.md](docs/azure-deployment-design.md).
