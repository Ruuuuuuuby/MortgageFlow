# MortgageFlow Frontend

## Architecture

The React 19, TypeScript, and Vite application uses React Router for page routes, Material UI for accessible controls, TanStack Query for cached server state and polling, Axios for HTTP, React Hook Form with Zod for loan form validation, and Recharts for backend-driven portfolio status charts. The typed API client is in `frontend/src/api.ts`; the contracts in `types.ts` mirror the .NET response records.

All browser calls use same-origin `/api` paths. The Nginx container proxies these paths to YARP on the Compose network; the browser never resolves Docker service names or calls individual services. No Mock Encompass credentials are sent to the browser.

## Pages

- Dashboard reads loan, integration, and outbox statistics and recent loan records. A missing service's figures display as unavailable.
- Loans supports server-side search, status filtering, pagination, create, edit, details, and confirmed delete.
- Loan detail shows the persisted loan, audit entries, external mapping, temporary validation inputs, validation issues/calculations, and explicit manual synchronization.
- Encompass Simulator sends the current snapshot to FieldChange and BeforeCommit, displays custom fields, validation, cancellation, and the ordered event trace. It is an educational simulator and does not use the proprietary Encompass SDK.
- Integration Monitor polls active jobs, shows attempts and mappings, and offers retry for dead-lettered jobs.
- Outbox Monitor polls active messages, provides status filters and details, and offers eligible manual retry. Raw payloads are not returned by the API or rendered.
- System Health reads gateway readiness aggregation for Loan, Validation, Integration, and Mock Encompass services. Mock administrative and fault-control routes are not proxied.

## Forms and errors

Zod checks fields before submission; backend validation remains authoritative. Edits use the loan response's `RowVersion` unchanged. A 409 displays the ProblemDetails response and reload option; the app never silently overwrites a concurrent edit. Other 400, 404, 429, 503, cancellation, and network failures map to readable inline alerts. Correlation IDs are shown when returned.

Loan validation inputs are temporary and are not saved to LoanDb. A manual sync generates one idempotency key per user action; the mutation has no automatic retry. Query requests receive AbortSignals, and simulator responses are gated by request generation so older responses cannot replace newer state. Integration and outbox lists poll every five seconds while unfiltered or in active states, and stop polling for terminal-only filters or on unmount.

## Local development

```sh
cd frontend
npm ci
npm run dev
```

Vite defaults to same-origin `/api`; set `VITE_API_BASE_URL` only when a different browser-reachable gateway URL is needed. For checks run `npm run typecheck`, `npm run lint`, `npm test`, and `npm run build`.

## Docker

The Node 24 build stage creates static assets; Nginx serves them on container port 80 and proxies `/api` to `api-gateway:8080`. Compose binds host port 5173 to localhost on `mortgageflow-network`. Direct nested routes, including the React System Health page, fall back to `index.html` for browser refresh.

## Demonstration workflow

Open Dashboard, create a fictional loan, inspect details and audit history, supply temporary underwriting facts and validate, edit the loan, then observe the Outbox and Integration monitors. Use the Simulator separately to edit a sample field and run BeforeCommit with either valid values or deliberately missing required information. Loan deletion does not synchronize a deletion event.
