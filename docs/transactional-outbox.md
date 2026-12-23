# Transactional Outbox

Loan create/update writes the loan, audit/status history, and a versioned `LoanCreated`/`LoanUpdated` outbox row in one SQL Server transaction. No event is written for rejected/stale or unchanged updates. Delete synchronization and migration-time events for seed rows are out of scope.

The hosted `OutboxDispatcher` claims rows with SQL Server `UPDLOCK`/`READPAST`, a lease and random claim token. It commits the claim before making HTTP calls, then marks completion only when Integration Service durably accepts the job. Claim token plus rowversion fences expired workers. Expired claims are recovered; bounded exponential retry handles network failures, 408, 429, and 5xx. Permanent errors and exhausted attempts become dead-lettered and can be manually retried through local demonstration management APIs. Payloads are omitted from management responses.

Delivery is at least once, not exactly once. The immutable EventId is sent as the integration idempotency key. Integration jobs carry the Loan SQL rowversion; work is ordered per loan where pending jobs permit, and the external mock refuses older aggregate versions. This favors latest-state synchronization when its Loan Service snapshot is newer than the event. There remains a failure window after an external call succeeds and before local completion is stored. The mock now persists state and idempotency in a dedicated SQLite volume across container restarts. It remains an educational single-node mock, not proof of a real provider's idempotency guarantees.

LoanDb owns outbox data; IntegrationDb owns jobs, attempts, and mappings. No transaction spans databases or HTTP. In a future architecture, Kafka could replace HTTP delivery while retaining the outbox dispatcher as producer; this demo does not add a broker. Production deployment needs authorization on outbox management, encrypted transport, secrets management, operational alerting, and durable downstream idempotency.

## Failure recovery demonstration

Create/update a uniquely numbered fictional loan, stop only `integration-service`, and confirm LoanDb contains the loan and Pending/RetryScheduled outbox row. Restart Integration Service and observe retry, a durable accepted job, and eventual mapping. Do not stop SQL Server. The APIs are `POST /api/loans`, `GET /api/outbox/messages`, and Integration Service's `/api/integrations/jobs` and `/api/integrations/mappings/{loanId}`.
