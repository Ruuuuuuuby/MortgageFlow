# Security review and limitations

## Scope and confirmed issues

This is a localhost educational demo, not suitable for public exposure as-is. Confirmed: management routes have no user authentication/authorization; internal HTTP is unencrypted; local SQL configuration disables transport encryption; Mock Encompass tokens and fault controls are demonstration mechanisms. Loan Service previously translated every `DbUpdateException` to 409; it now distinguishes SQL Server unique/FK conflicts (409), transient SQL unavailability (503), unexpected database failures (500), and rowversion conflicts (409), with generic details and correlation IDs. Review the classification when adding provider-specific errors.

Potential risks: same SQL Server administrator credential is currently used by both service connection strings in Compose; split least-privilege accounts require deliberate SQL provisioning and are not performed automatically. Local certificate trust needs a developer-installed trusted certificate before enabling SQL encryption; `TrustServerCertificate=True` is not a production trust model. Reconciliation against a real external API needs provider-supported idempotency and version semantics.

## Safeguards in this demo

- `.env` is ignored; configure secrets locally and never commit it.
- Compose host ports bind to localhost; the mock is not exposed through YARP.
- Gateway CORS allows the local frontend origin only.
- Sensitive request bodies and bearer tokens are not logged; API error detail is sanitized.
- Docker application images use non-root users where configured.
- SQLite mock data is persisted to a dedicated named volume, separate from SQL databases.
- Swagger/fault controls should remain development-only.

Do not expose the app publicly without authentication, authorization on management operations, TLS, secret rotation, least-privilege database accounts, rate limiting, threat modeling, backup/restore, and production monitoring. Check current dependency advisories before release. The frontend registry audit could not be completed in the current offline environment; no claim of zero advisories is made.

## Data and delivery limits

All demo records are fictional. Validation thresholds are educational and are not universal underwriting requirements. Distributed delivery is at-least-once, not exactly-once. The mock SQLite database is local and single-node. An external side effect may complete before a worker persists completion, so recovery can redeliver. Loan deletions are not synchronized. Demo retry/management endpoints are not authorized for production use.

## Optional SQL login split (not applied)

The current Compose setup uses its existing SQL administrator login for convenience. Splitting service accounts needs an authorized SQL administrator and two strong secrets supplied through the local secret mechanism; no passwords are provided here. Recommended sequence:

1. A DBA creates separate SQL logins using a secure SQL session (never put passwords in source, command history, or logs): `CREATE LOGIN [MortgageFlowLoanApp] WITH PASSWORD = '<securely supplied secret>';` and `CREATE LOGIN [MortgageFlowIntegrationApp] WITH PASSWORD = '<securely supplied secret>';`.
2. In `LoanDb`, create `MortgageFlowLoanApp` user for its login and grant only the runtime rights required: `CREATE USER [MortgageFlowLoanApp] FOR LOGIN [MortgageFlowLoanApp]; ALTER ROLE db_datareader ADD MEMBER [MortgageFlowLoanApp]; ALTER ROLE db_datawriter ADD MEMBER [MortgageFlowLoanApp];`.
3. In `IntegrationDb`, create the analogous `MortgageFlowIntegrationApp` user and grant reader/writer roles. Neither identity receives access to the other database.
4. For least privilege, run EF migrations with a separately controlled migration identity. Set `Database__ApplyMigrationsOnStartup=false` for runtime containers, deploy the migration with the migration identity, and then update each service’s connection string through a secret manager/local ignored environment. Verify health and CRUD before removing any prior connection configuration.
5. Confirm each runtime identity cannot read the other database and that migration deployment can still create/update the owned schema.

This is a future operator procedure, not completed configuration; the current app applies migrations at startup and would need the startup flag changed before the runtime logins can be used.
