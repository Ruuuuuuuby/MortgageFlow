# Mortgage validation and Encompass plugin simulator

## Scope

The Validation Service is a stateless .NET 10 Web API on port 5002. It receives a loan snapshot, calculates mortgage values, and returns validation issues. It does not connect to LoanDb. The Loan Service owns persistence and calls `http://validation-service:8080` through a typed `HttpClient` when a caller requests persisted-loan validation.

The plugin simulator is an educational, cross-platform model of event-driven loan workflows. It is **not** the proprietary ICE Mortgage Technology Encompass SDK, does not load SDK binaries, and does not connect to Encompass. The names and event lifecycle demonstrate concepts only.

## Mortgage calculations

Rates and ratios are decimal percentages. Principal and interest are rounded to cents using midpoint-away-from-zero rounding.

- `LTV = loan amount / property value × 100`. Both values are required and positive.
- `Monthly P&I = P × r × (1 + r)^n / ((1 + r)^n − 1)`, where `r` is annual percentage rate divided by 1200 and `n` is term in months. At zero interest, payment is `P / n`.
- `Total monthly housing expenses = monthly P&I + monthly property taxes + monthly insurance + monthly HOA`.
- `DTI = (monthly debt payments + total monthly housing expenses) / gross monthly income × 100`.

The calculator rejects missing values, nonpositive denominators, negative expenses, rates outside 0–100%, and terms outside 1–480 months. For an expense component that does not apply, callers must explicitly provide zero. The service does not estimate missing income, debts, property value, taxes, insurance, HOA, or credit score.

## Demonstration validation rules

Rules implement `ILoanValidationRule` and are registered through dependency injection. The strategy interface lets the engine enumerate rules without hard-coding rule behavior into a controller. Results have Error, Warning, or Information severity.

- Missing identifiers and required financial inputs, invalid required amounts, invalid monthly expenses, invalid interest rate/term, and credit scores outside 300–850 are blocking errors.
- DTI above 43% is a warning.
- LTV above 80% is a warning.
- Credit score below 620 is a manual-review warning.
- Each evaluation includes an information message stating the educational nature of the rules.

These thresholds are configurable demonstration values, **not universal underwriting requirements**, eligibility standards, or a credit decision.

## Plugin lifecycle and events

Each simulator request creates a new `SimulatedLoan` context and fresh plugin instances; no mutable loan instance is registered as a singleton. `ILoanContext` exposes the loan snapshot, events, trace, and controlled field operations. `ILoanPlugin` exposes initialization and disposal.

1. Plugins subscribe to `FieldChange` or `BeforeCommit` using `EventHandler<T>` delegates.
2. `FieldChange` updates one known field and raises one event. `MortgageCalculationPlugin` recalculates the dependent values and writes custom fields.
3. Derived writes use `SetCalculatedField`, which records the update without raising another field event. The context also guards nested field-change dispatch, preventing recursive event loops.
4. `BeforeCommit` raises a cancellable event. `LoanValidationPlugin` runs every validation strategy and sets `Cancel` when any Error exists. Warnings and information do not cancel the simulated commit.
5. Plugins unsubscribe during disposal. The response includes the ordered trace, including subscriptions, event handlers, custom-field updates, commit outcome, and unsubscriptions.

The simulator fields are `CX.DEMO.DTI`, `CX.DEMO.LTV`, `CX.DEMO.MONTHLYPAYMENT`, and `CX.DEMO.VALIDATIONSTATUS`. They exist only in the request-scoped in-memory context and are not persisted.

## APIs and integration

The Validation Service exposes health, service info, rule descriptions, validation evaluation, DTI/LTV/payment calculations, field-change simulation, and before-commit simulation. Its Swagger UI is available at `http://localhost:5002/swagger`.

The Loan Service `POST /api/loans/{id}/validate` retrieves the persisted loan from LoanDb. It combines that record's loan number, borrower, principal, rate, and term with property value, income, debts, monthly expense components, and credit score supplied in the request. It forwards that snapshot to the Validation Service. Missing caller-provided facts remain missing and are reported as blocking errors. Timeout or service unavailability returns HTTP 503; caller cancellation is propagated.

The simulator has no proprietary SDK compatibility guarantee. Its interfaces and event names are intentionally illustrative and should not be treated as vendor API signatures.
