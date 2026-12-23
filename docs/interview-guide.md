# MortgageFlow interview guide

## 60-second introduction

MortgageFlow is a portfolio demonstration of mortgage loan operations and integration patterns. A React/TypeScript frontend calls a .NET 10 YARP gateway. Loan Service owns loan, audit, and outbox data in SQL Server; Validation Service applies configurable demonstration rules; Integration Service owns durable jobs and attempts, then calls a separate educational mock loan-origination API. The project demonstrates async workers, idempotency, retries, SQL Server concurrency, and a simulator for familiar loan plugin events. It is not a production underwriting system and does not use the real Encompass SDK or customer data.

## Two-minute architecture walkthrough

The browser sends requests through YARP, which routes by path and propagates correlation IDs. Loan Service validates DTOs and uses EF Core/SQL Server; on create/update it writes the loan, audit, and a versioned outbox event in a local transaction. A BackgroundService claims outbox rows under a lease, ends its transaction before HTTP, and delivers a stable EventId idempotency key. Integration Service stores an idempotent job in IntegrationDb and acknowledges only after persistence. Its worker fetches the current loan snapshot from Loan Service and synchronizes to the mock API. RowVersion rejects stale writes; leases and claim tokens fence stale workers. At-least-once delivery and external uncertainty remain, so exactly-once is not claimed.

## Mortgage workflow and concepts

The demo uses principal, interest rate, term, property value, income, debt, housing expense, and credit score to calculate payment, LTV, and DTI. Rules return Error, Warning, or Information. Thresholds are configurable examples, not universal underwriting policy. Temporary validation inputs are not saved as permanent loan facts unless the persistence contract explicitly says so.

C# concepts shown include encapsulated domain objects, interfaces (`ILoanService`, client abstractions, validation strategies), event delegates and `EventHandler`, DI scopes, LINQ/IQueryable, async/await, cancellation, hosted services, options, middleware, typed clients, ProblemDetails, and integration testing. EF Core maps relationships/indexes, migrations, transactions, rowversion, and SQL Server-specific atomic claims. React uses typed API modules, query caching, controlled forms, schema validation, and stale response handling.

## Interview questions and concise answers

1. **Why separate services?** To demonstrate explicit data ownership and focused responsibilities; it adds operational complexity and is not required for every product.
2. **What is the Loan Service boundary?** It owns loan data, audit history, outbox persistence, and loan CRUD.
3. **Why use DTOs?** They stabilize API contracts and prevent EF entities from becoming the external schema.
4. **Why `IQueryable`?** It composes server-side filters before async materialization, avoiding loading an entire table.
5. **Why async/await?** Database and HTTP waits should not block request/worker threads; cancellation flows through calls.
6. **What does DI provide?** Explicit dependencies, scoped DbContexts, test seams, and centralized lifetime management.
7. **How do events/delegates appear in the simulator?** Plugins subscribe to FieldChange/BeforeCommit events; handlers recalculate or validate and can unsubscribe.
8. **How are recursive events prevented?** Plugin updates are guarded so derived-field writes do not re-enter the same calculation path.
9. **What is the RowVersion?** SQL Server increments an 8-byte concurrency token; the API compares the caller’s token and returns 409 on stale updates.
10. **Why not last-write-wins?** It would silently discard a user’s concurrent change; the UI prompts reload/reconciliation.
11. **What is a local transaction boundary?** Loan, audit, and outbox rows commit together in LoanDb.
12. **What is the dual-write problem?** Committing SQL and separately calling another service can leave one side updated and the other not.
13. **What does an outbox solve?** It makes local state and event intent atomic; a dispatcher sends the event later.
14. **Is delivery exactly once?** No. It is at-least-once; durable idempotency reduces duplicate effects.
15. **Why stable EventId idempotency?** A retry of one event must reuse the same key; different loan updates get different event IDs.
16. **What is claim fencing?** A unique claim token is checked at completion so an expired prior worker cannot overwrite a replacement worker’s state.
17. **Why use a lease?** It recovers work after process death; lease expiry cannot reveal whether a remote side effect succeeded.
18. **How is retry bounded?** Transient network/timeout/408/429/5xx failures use exponential backoff and max attempts; permanent client failures dead-letter.
19. **What belongs in a dead letter?** Sanitized reason and attempt context for inspection/manual retry, not raw borrower payloads.
20. **Why avoid an open transaction over HTTP?** It holds locks and connections while waiting on an unreliable dependency.
21. **What does IntegrationDb own?** Integration jobs, attempts, and external loan mappings; it does not query LoanDb tables.
22. **How does the worker get loan data?** Through the Loan Service API using a typed HTTP client.
23. **What is the mock API?** A fictional educational REST service with its own durable SQLite state, not Encompass Developer Connect.
24. **Why persist mock state?** To avoid losing external records/idempotency when its container restarts while IntegrationDb retains mappings.
25. **How is OAuth represented?** A local mock issues expiring bearer tokens; this is not a real identity provider integration.
26. **Why YARP?** It centralizes browser routing and correlation handling while preserving service ownership.
27. **How does the frontend handle errors?** It maps ProblemDetails/status codes, surfaces correlation IDs, and treats 409 as a reload/reconcile action.
28. **Why not retry POST automatically in the browser?** Non-idempotent mutations can duplicate records; backend idempotency or explicit user action is required.
29. **Why React Query?** It handles server-state cache, invalidation, loading, and bounded polling for active jobs.
30. **What does the simulator’s DTI mean?** Monthly debt plus proposed housing costs divided by gross monthly income, expressed as a percent.
31. **What is LTV?** Principal divided by property value, expressed as a percent; zero/missing denominator is invalid.
32. **Why decimal for money?** Decimal avoids binary floating-point representation error in financial amounts.
33. **How do tests distinguish SQL behavior?** Transaction/locking tests use actual SQL Server and are skipped unless isolated connection variables are provided.
34. **Why not EF InMemory for concurrency?** It does not reproduce SQL Server transactions, rowversion, constraints, or locking semantics.
35. **How does BackgroundService differ from Windows Service?** `BackgroundService` is a hosted process abstraction; it can run under systemd/Windows Service integration, while a Windows Service is an OS hosting/management model.
36. **What if Integration Service is down?** Outbox messages stay pending/retry; dispatcher backs off and resumes after service recovery.
37. **What if external success precedes local completion?** Delivery can repeat. Stable idempotency helps, but the mock reset/real provider semantics remain a limitation.
38. **Why do health checks separate liveness and readiness?** Liveness says process responds; readiness tests required dependencies before traffic/work is accepted.
39. **What is a typed HttpClient?** A DI-managed client with configured base address, timeout, and domain methods; it uses IHttpClientFactory lifecycle handling.
40. **What would change for production?** Authentication/authorization, TLS, least-privilege identities, secrets, durable provider semantics, observability, rate controls, backups, and threat review.
41. **What is a Spring Boot equivalent for DI?** Spring’s application context and constructor injection play similar roles.
42. **What is the Spring equivalent for a hosted worker?** `@Scheduled` or a managed `SmartLifecycle`/worker component, with deployment-specific process supervision.
43. **What is the JPA equivalent?** EF Core and JPA both map object models and query databases, but APIs, tracking, and migration tools differ.
44. **What is the Java equivalent to `CancellationToken`?** Usually interruption or an explicit cancellation/deadline abstraction; propagation is not automatic across all libraries.
45. **What is the practical limit of this portfolio?** Local demo scale and test coverage; no production deployment, actual Encompass SDK, real underwriting rules, or measured performance claims.

## Honest scope

No real customer, production, or performance claims are made. Future Azure architecture is a proposal only. See [security and limitations](security-and-limitations.md).
