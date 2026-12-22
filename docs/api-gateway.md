# API Gateway

MortgageFlow.ApiGateway uses YARP to forward the public `/api/loans`, `/api/outbox`, `/api/validation`, `/api/simulator`, and `/api/integrations` paths to their corresponding services on the Compose network. Collection and nested paths are separate catch-all routes; the mock Encompass service is intentionally not routed. Direct service ports remain available for local demonstrations.

The gateway accepts a Guid `X-Correlation-ID` or creates one, forwards it, and returns it in the response. Structured request logs include method, route, status, duration, and correlation ID, never request bodies. Browser CORS is limited to `http://localhost:5173`. YARP forwards request semantics and query strings. There is no automatic retry policy, so non-idempotent requests are never repeated by the gateway. Proxy activity timeout uses YARP's default unless configured; clients should use bounded timeouts and retry only documented idempotent operations. Unavailable destinations surface as a gateway failure (normally 502/503).

`/health` and `/health/ready` report gateway process health; they do not establish that every downstream service is ready. Production use needs authentication, authorization, rate limiting, TLS termination, and carefully configured per-route timeouts.
