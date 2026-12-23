# Testing guide

## Local checks

Run `dotnet build MortgageFlow.sln`, `dotnet test MortgageFlow.sln`, and in `frontend/`: `npm ci`, `npm run typecheck`, `npm run lint`, `npm test`, `npm run build`.

## SQL Server integration tests

Tests use real SQL Server only and are skipped when their connection variable is absent. Set `LOANDB_TEST_CONNECTION` to a dedicated database whose name contains `PhaseF_Test` or ends in `_CI`, and `INTEGRATION_TEST_CONNECTION` to a separate isolated test database. Never point either variable at `LoanDb` or `IntegrationDb`. Tests migrate the test database and clean their uniquely identified records, not the database. Example (use your own local SQL Server credentials without printing them):

```sh
export LOANDB_TEST_CONNECTION='Server=localhost,1433;Database=LoanDb_PhaseF_Test;User Id=sa;Password=<local-only>;Encrypt=False;TrustServerCertificate=True'
export INTEGRATION_TEST_CONNECTION='Server=localhost,1433;Database=IntegrationDb_PhaseF_Test;User Id=sa;Password=<local-only>;Encrypt=False;TrustServerCertificate=True'
dotnet test MortgageFlow.sln
```

The CI workflow provisions an ephemeral SQL Server service and supplies CI-only values. Unit tests and SQL integration tests are reported separately. No EF InMemory provider is used for SQL transaction/locking assertions.

## Coverage scope

Current unit suites cover validation calculations, integration policies/job behavior, loan outbox policy, and frontend form/API behavior. SQL Server tests cover IntegrationDb idempotency/claim/recovery and LoanDb atomic create/audit/outbox, no-op/stale update, concurrent claims, and fencing. Gateway contract tests assert configured route coverage and exclusion of the mock API. Full browser workflows and Docker recovery are manual runtime checks, not unit test claims.

## Existing Docker test runner

Run the full backend suite, including the SQL Server tests, against isolated databases without targeting the demo databases:

```sh
docker compose --profile testing run --build --rm integration-test-runner
```

The runner uses `LoanDb_PhaseF_Test` and `IntegrationDb_PhaseF_Test`. It creates/migrates those databases within the existing SQL Server volume and cleans only its uniquely identified test records; it does not drop databases or volumes. Both SQL test attributes reject database names outside `PhaseF_Test` or `_CI`.
