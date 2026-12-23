# Integration Service and Mock Encompass

## Architecture and data ownership

The Integration Service is a .NET 10 controller-based API on port 5003. It owns `IntegrationDb`, which contains integration jobs, attempts, and external loan mappings. It never opens a LoanDb connection. It reads loan snapshots through the Loan Service REST API at `http://loan-service:8080`. The Validation Service and Loan Service remain separate; synchronization is explicit and does not run automatically on loan creation or update.

The fictional Mock Encompass Developer Connect service listens on port 5004. It demonstrates OAuth-style client credentials, loan/borrower/document operations, bearer authorization, and deterministic development fault injection. It is not the proprietary Encompass Developer Connect API, does not use real credentials, and has no SDK dependency.

Request flow: caller submits `POST /api/integrations/loans/{loanId}/sync` with an `Idempotency-Key`; Integration Service stores/returns a job and responds 202; `IntegrationWorker` claims it; a scoped processor reads the loan over HTTP, maps it to an external contract, obtains a cached mock token, creates or updates the mock loan, records the external mapping and attempt, then marks the job succeeded.

## Database schema and job lifecycle

`IntegrationJobs` contains the state, idempotency key, attempts budget, retry time, sanitized last error, correlation id, UTC timestamps, and SQL Server `rowversion`. `IntegrationAttempts` is a child history table with a unique `(IntegrationJobId, AttemptNumber)` key. `ExternalLoanMappings` has unique internal and external loan ids. These are integration identifiers only; there is no foreign key to LoanDb.

States are `Pending`, `Processing`, `RetryScheduled`, `Succeeded`, and `DeadLettered`. The state machine validates transitions. SQL Server `UPDLOCK, READPAST, ROWLOCK` selection and update claim one eligible row in a short transaction. That transaction is committed before any HTTP call. No database transaction is held across network I/O.

The BackgroundService uses `PeriodicTimer`, creates a DI scope for each processing unit, and drains queued jobs before waiting for the next poll. Shutdown cancellation propagates. A cancelled in-flight job stays `Processing`; its attempt may remain open. A job whose `UpdatedAt` is older than the configurable lease (default 120 seconds) is recovered to `RetryScheduled` or `DeadLettered`, and an open attempt is closed with an “outcome is unknown” reason. The external idempotency key makes a repeat create safe while the mock’s idempotency state survives.

`BackgroundService`/`IHostedService` is hosted inside the ASP.NET Core process and participates in host startup, DI, logging, cancellation, and shutdown. A Windows Service is an operating-system service process with SCM lifecycle integration; the worker here is not a Windows Service and runs cross-platform in the container.

## Retry, dead letters, and delivery guarantees

408, 429, 5xx, network failures, and timeouts are transient. Other 4xx responses such as 400 are permanent. A bounded exponential delay is used (`base × 2^(attempt−1)`, capped by configuration), and a valid `Retry-After` takes precedence within configured bounds. HTTP clients do not perform a second transient retry loop, so attempts are not multiplied. `AttemptCount` is incremented atomically when a job is claimed. Exhausted and permanent failures become `DeadLettered` with sanitized status-based reasons; response bodies and borrower data are not copied to error logs or attempt messages.

Only dead-lettered jobs can be manually retried. Manual retry retains the lifetime attempt sequence and extends `MaxAttempts` by one configured retry budget. It preserves the job idempotency key and correlation id.

Callers must supply an `Idempotency-Key`. The IntegrationDb unique index prevents duplicate job rows; duplicate concurrent requests resolve to the winning job. External creation uses a stable key derived from internal loan id across retries and future sync jobs. The external mapping drives subsequent updates. This provides idempotent request handling and at-least-once job delivery, not exactly-once distributed execution. The mock stores external loans and idempotency keys in a separate SQLite database mounted on a dedicated Docker volume. Existing mappings are checked against the mock; if a mapped record is missing after a legacy in-memory restart, a recovery create uses the stable internal-loan key and updates only that loan mapping. This still cannot remove the distributed failure window if an external side effect succeeds before local completion is stored. Phase D outbox delivery is not included.

## OAuth-style token handling

Integration Service requests a `client_credentials` token from `/oauth/token`. `EncompassTokenProvider` caches tokens until 20 seconds before expiry and uses `SemaphoreSlim` to make refresh single-flight across concurrent jobs. A 401 invalidates the cached token and allows one authenticated retry. Tokens, client secrets, and borrower payloads are never logged.

The committed `appsettings.Development.json` values `mortgageflow-demo-client` and `local-demo-secret-change-me` are explicitly development-only mock credentials, not real or production credentials. Compose allows replacing them with `MOCK_ENCOMPASS_CLIENT_ID` and `MOCK_ENCOMPASS_CLIENT_SECRET`. Production deployments must supply their own secure configuration.

## Mock API and fault injection

The mock implements token issuance; loan create/get/update; borrower get/update; and document metadata create/list. External ids use synthetic `MOCK-*` values. External loan, borrower, document metadata, aggregate version, and creation idempotency state are persisted in SQLite. OAuth-style tokens remain in memory and expire; SQLite state is local demo state and is not shared across replicas.

In Development only, authenticated `POST /api/dev/faults` configures the next N API operations to return 429, 500, 503, 400, or delay long enough to time out the Integration Service client. The finite failure count then returns to normal; `POST /api/dev/faults/reset` clears it immediately. Fault control actions return 404 outside Development. OAuth token issuance and fault-control requests are excluded from failure consumption so a configured fault targets a mock business API operation.

## Example requests

See `services/MortgageFlow.IntegrationService/IntegrationService.http` and `services/MortgageFlow.MockEncompassService/MockEncompassService.http`. A sync request must include an idempotency key:

```http
POST http://localhost:5003/api/integrations/loans/1/sync
Idempotency-Key: phasec-demo-sync-001
X-Correlation-ID: 9e21f204-85a6-4ad3-b2a2-3b43ca5f07b9
```

## Runtime and SQL tests

Run `docker compose up -d --build` to start the existing SQL Server plus Loan, Validation, Integration, and Mock Encompass services. Integration Service applies only its IntegrationDb migration on startup. No LoanDb migration is part of Phase C.

`dotnet test MortgageFlow.sln` runs unit/regression tests and reports SQL Server tests skipped unless `INTEGRATION_TEST_CONNECTION` is set. To execute the SQL Server-backed unique-key, concurrent-claim, and lease-recovery tests against the existing IntegrationDb without adding a host-side password, run:

```sh
docker compose --profile testing run --rm integration-test-runner
```

The test runner excludes `.env` from its Docker build context and receives the database connection through Compose interpolation. SQL tests generate unique test identifiers and remove only their own rows.
