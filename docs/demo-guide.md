# 5–10 minute demo guide

Use fictional data only and keep the uniquely named demo record if useful. Start services with `docker compose up -d --build`; confirm all containers with `docker compose ps`.

1. Open `http://localhost:5173` and show dashboard totals. If integrations/outbox are empty, describe that as current state rather than historical metrics.
2. Create loan `MF-DEMO-PHASEF-01`, borrower “Riley Example”, principal `$325,000`, rate `6.25%`, term `360`, address `42 Demo Street, Portland, OR`.
3. Open details. Show the created audit entry and the SQL-backed RowVersion token (the UI handles it without editing it manually).
4. Edit the principal to `$326,000`. Refresh details and show the update audit entry plus new outbox event.
5. Enter temporary underwriting inputs: property value `$400,000`, gross monthly income `$12,000`, existing debt `$1,000`, housing costs as requested by the form, and credit score `700`. Explain inputs are request-only unless the API contract says otherwise.
6. In Encompass Simulator, change principal and execute FieldChange. Show recalculated DTI/LTV/payment, custom fields, and ordered event trace. Try an invalid required value for a blocking BeforeCommit; then a valid scenario with warnings to show allowed commit.
7. Open Outbox Monitor and Integration Monitor. Show publication, job attempts/status, and mapping. A delivery can take a poll interval.
8. Restart only Mock Encompass with `docker compose restart mock-encompass-service`; verify its mapped external loan still exists through service APIs and that SQLite volume remains mounted.
9. To demonstrate stale edits, load a loan twice in separate tabs, save one, then submit the older copy. Expected result is HTTP 409 and a reload prompt rather than silent overwrite.

Troubleshooting: check `/health/ready` on SQL-backed services, `docker compose logs --tail=100 integration-service loan-service mock-encompass-service`, and correlation IDs in API responses. The mock is not reachable through the public gateway routes. Avoid removing volumes with `docker compose down -v`.
