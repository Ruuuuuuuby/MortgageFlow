# Architecture

## Service boundaries

The browser calls only the YARP gateway. Loan Service owns `LoanDb` and its loan/audit/outbox transaction. Integration Service owns `IntegrationDb` and never queries LoanDb directly; it reads loan snapshots through Loan Service HTTP APIs. Validation is stateless. Mock Encompass has a separate SQLite file/volume and short-lived in-memory tokens.

```mermaid
flowchart LR
  UI[React UI] -->|same-origin /api| Y[YARP]
  Y --> L[Loan Service]
  Y --> V[Validation Service]
  Y --> I[Integration Service]
  L --> DB[(LoanDb)]
  I --> IDB[(IntegrationDb)]
  L -->|atomic loan + audit + event| DB
  L -->|background delivery, stable EventId key| I
  I -->|loan snapshot| L
  I --> M[Mock Encompass]
  M --> S[(SQLite volume)]
```

## Create/update and transactional outbox

```mermaid
sequenceDiagram
  participant UI
  participant L as Loan Service
  participant DB as SQL Server
  participant D as Outbox dispatcher
  participant I as Integration Service
  UI->>L: POST/PUT with correlation / RowVersion
  L->>DB: begin transaction
  L->>DB: loan + audit + OutboxMessage
  DB-->>L: commit
  L-->>UI: response
  D->>DB: claim row with lease token
  D->>I: sync event + stable EventId idempotency key
  I->>IDB: create or return idempotent job
  I-->>D: accepted after durable job write
  D->>DB: mark published if claim token still matches
```

The database transaction ends before network delivery. This removes the local dual-write gap; cross-service delivery remains at-least-once. Aggregate version and integration mapping are used to avoid older state being applied after newer state. In-memory external mock state from earlier runs is reconciled by checking a mapped ID and recreating through the stable loan creation key if missing; this cannot guarantee exactly-once behavior against a real external system.

## Simulator lifecycle

```mermaid
sequenceDiagram
  participant UI
  participant API as Validation Service
  participant P as MortgageCalculationPlugin
  participant E as LoanValidationPlugin
  UI->>API: FieldChange(snapshot, field, value)
  API->>P: FieldChange event
  P->>P: recalculate dependent fields/custom fields
  API-->>UI: updated snapshot + ordered trace
  UI->>API: BeforeCommit(snapshot)
  API->>E: run rules
  E-->>API: errors / warnings / information
  API-->>UI: allowed or cancelled + trace
```

This simulator models familiar event ideas only; it is not the proprietary SDK.

## Concurrency handling

SQL Server `rowversion` is returned to the frontend and required on update. A stale write is HTTP 409; users reload before retrying. Outbox and integration workers claim rows with SQL locking and a claim token/lease. A stale worker can only complete while its token still owns the row. Lease expiry can still create duplicate external side effects after an unknown network outcome; stable keys make repeated requests converge where the receiver supports them.

See [docs/transactional-outbox.md](transactional-outbox.md), [docs/integration-service.md](integration-service.md), and [docs/api-gateway.md](api-gateway.md).

## Integration worker retry lifecycle

```mermaid
stateDiagram-v2
  [*] --> Pending
  Pending --> Processing: atomic SQL claim + lease token
  RetryScheduled --> Processing: retry time eligible
  Processing --> Succeeded: external accepted + mapping persisted
  Processing --> RetryScheduled: transient failure / lease expiry
  Processing --> DeadLettered: permanent failure or attempts exhausted
  DeadLettered --> Pending: explicit manual retry
```

## Optimistic concurrency conflict

```mermaid
sequenceDiagram
  participant A as Editor A
  participant B as Editor B
  participant API as Loan Service
  participant DB as SQL Server
  A->>API: GET loan (RowVersion r1)
  B->>API: GET loan (RowVersion r1)
  A->>API: PUT with r1
  API->>DB: update WHERE RowVersion=r1
  DB-->>API: success and new RowVersion r2
  B->>API: PUT stale r1
  API->>API: detect mismatch / concurrency exception
  API-->>B: 409 ProblemDetails; reload required
```
