# Vault: a digital wallet & payments API

A production-style backend built with **.NET 10**, focused on the things that matter when money is involved:
**security, correct error handling, concurrency bugs, and staying fast under failure**.

> Built in phases. Each phase tackles one hard backend problem, shows the naive version failing, then fixes it.

![Vault dashboard](docs/screenshots/dashboard.png)

## Tech stack

| Area | Choice |
|---|---|
| Runtime / API | .NET 10 (LTS), ASP.NET Core minimal APIs, built-in validation |
| Data | PostgreSQL 18, EF Core 10, snake_case schema, migrations |
| Caching / locks | Redis 8 *(Phase 4)* |
| Observability | OpenTelemetry logs, traces and metrics → Aspire Dashboard |
| Web UI | React 19, TypeScript 7, Vite 8, TanStack Query, React Router |
| Testing | xUnit v3, Testcontainers (real Postgres in tests, no mocks) |
| Delivery | Docker Compose, GitHub Actions CI |

## Architecture

```
src/
  Vault.Domain          Business rules. Zero dependencies. Entities guard their own invariants.
  Vault.Application     Use cases. Returns Result<T> for expected failures instead of throwing.
  Vault.Infrastructure  EF Core + Postgres. Implements the application's abstractions.
  Vault.Api             HTTP edge: endpoints, Problem Details, validation, health, telemetry.
tests/
  Vault.UnitTests         Fast tests of domain rules.
  Vault.IntegrationTests  The real API against a throwaway Postgres container.
web/                      React + TypeScript single-page app.
```

Dependencies point inward: `Api → Application → Domain`, with `Infrastructure` plugged in at startup.

## Run it locally

Requirements: .NET 10 SDK, Node.js 24 and Docker Desktop.

```powershell
./scripts/setup-dev.ps1          # random DB password + JWT signing key into .env / user-secrets (nothing secret is committed)
docker compose up -d             # Postgres (port 5433), Redis, telemetry dashboard
dotnet run --project src/Vault.Api --launch-profile http

# second terminal
cd web; npm install; npm run dev
```

| URL | What |
|---|---|
| http://localhost:5173 | **The web app** |
| http://localhost:5119/scalar | Interactive API docs: register, log in, paste the `accessToken` into "Authorize" |
| http://localhost:18888 | Logs, traces & metrics dashboard |
| http://localhost:5119/health/ready | Readiness (checks the database) |

Run all tests (Docker must be running): `dotnet test`

## Error handling

Every error, expected or not, leaves the API in one consistent shape: **RFC 9457 Problem Details**.

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Bad Request",
  "status": 400,
  "detail": "Amount must have at most 2 decimal places.",
  "instance": "POST /api/v1/wallets/01a2.../deposits",
  "code": "wallet.amount_too_precise",
  "traceId": "3e01e6234ea4e7b56e49bfc79e6713dc"
}
```

- **`code`** is stable and machine-readable, so clients switch on it instead of parsing messages.
- **`traceId`** links to the request's full trace (every log line and SQL query) in the dashboard.
- **Expected failures** (validation, not found, rule violations) are `Result` values, not exceptions.
- **Unexpected failures** are caught by one global handler: logged in full, returned as a generic 500. Stack traces never reach clients (covered by a test).

## Security

Every control below is covered by an integration test against the real API ([SecurityTests](tests/Vault.IntegrationTests/SecurityTests.cs), [AuthTests](tests/Vault.IntegrationTests/AuthTests.cs)).

| Threat | Defence |
|---|---|
| Stolen database | Passwords: salted PBKDF2 (ASP.NET Identity hasher), re-hashed automatically when settings are upgraded. Refresh tokens: only SHA-256 hashes stored. |
| Stolen refresh token | **Rotation + reuse detection.** Each refresh token works once. Presenting a used one revokes the whole session, logging out the attacker too. |
| Stolen access token | Lives 15 minutes. Signature, issuer, audience, expiry and algorithm all validated (`alg: none` and algorithm-confusion attacks rejected). |
| Brute-force login | Account locks for 15 minutes after 5 failures. Auth endpoints limited to 10 requests/min per IP (`429` + `Retry-After`). |
| User enumeration | Unknown email, wrong password and locked account return the **same** response, and the unknown-email path runs a dummy hash so the **timing** is the same too. |
| IDOR (reading other users' data) | Every query filters on the caller's id. Another user's wallet returns `404`, not `403`, so ids can't even be probed. |
| Forgetting `[Authorize]` | **Secure by default:** a fallback policy requires login on every endpoint; public ones must opt out explicitly. |
| Oversized / malicious input | 64 KB request body limit, max lengths checked before hashing, user-agent truncated before storage. |
| Browser-side attacks | `nosniff`, `X-Frame-Options: DENY`, CSP `default-src 'none'`, `no-referrer`, `Cache-Control: no-store`. No `Server` banner. |
| Vulnerable dependencies | `NuGetAudit` fails the build. It already caught one (`Microsoft.Bcl.Cryptography` GHSA-jhxf-6qff-p2jg), which is pinned to a patched version. |
| "Who did this?" | Append-only audit log (logins, failures, lockouts, token reuse, wallet actions) with IP and user agent, written in the **same transaction** as the action. |

Known trade-off: registering an existing email returns `409`, which reveals that the email is registered.
The fully private flow ("check your inbox") needs email delivery, so it's planned for a later phase.

## Moving money correctly under concurrency

### The bug, proven first
Phase 1 shipped a deposit endpoint with a deliberate read-modify-write. A test fires **20 deposits of 10 at the same moment**:

```
Expected: 200
Actual:   10.00
```

All 20 requests returned `200 OK`, yet 95% of the money vanished. Every request read the balance as 0, added 10, and the last write won.
The test ([ConcurrencyTests](tests/Vault.IntegrationTests/ConcurrencyTests.cs)) was written **before** the fix, failed, and now passes.

### The fix
| Problem | Solution |
|---|---|
| Lost updates (two requests overwrite each other) | `SELECT ... FOR UPDATE`: each money request locks its wallet rows, so requests on the same wallet run one at a time. Different wallets stay fully parallel. |
| Double-spend (10 × $20 transfers from a $100 wallet) | The funds check runs **under the lock**, against the current balance. Exactly 5 succeed and 5 get `422 insufficient_funds`. Tested. |
| Deadlock (A→B and B→A at the same time) | Rows are always locked **in id order**, so no two requests can wait on each other in a cycle. Tested with 20 opposing transfers. |
| Some future code path forgets to lock | Postgres `xmin` row version on wallets: a stale write fails with `409` instead of losing money. |
| A bug corrupts a balance anyway | `CHECK (balance >= 0)` on wallets and on every ledger entry's `balance_after`. |

Why pessimistic rather than optimistic locking: on a busy wallet, optimistic locking turns contention into retry storms. Money operations are short, so a brief row lock is cheaper and simpler.

### The ledger
Balances are never just edited. Every movement writes an append-only **ledger**: one `ledger_transactions` row per event, plus one `ledger_entries` row per wallet touched.
A transfer writes two entries that sum to zero. The invariant `wallets.balance = SUM(ledger_entries.amount)` is asserted after every concurrency test.
The migration that introduced the ledger **backfilled an opening-balance entry** for wallets that already held money, so the invariant holds for existing data too.

### Idempotency: the money moves once
Deposits and transfers require an `Idempotency-Key` header (as Stripe does).

| Situation | Result |
|---|---|
| Retry with the same key and same request | The stored response is returned with `Idempotent-Replayed: true`. No money moves. |
| 10 identical requests **at the same moment** | The key's unique row makes 9 of them wait for the first, then replay it. Money moves once (tested). |
| Same key, different request | `422 idempotency.key_reused`: almost certainly a client bug. |
| The first attempt failed (for example insufficient funds) | Nothing was stored, so the client can retry with the same key. |

The key claim, the money movement, the ledger rows and the stored response are all written in **one database transaction**: either all of them happen, or none.
The web app creates the key when the user clicks, and reuses it for automatic retries after a network error, which is what makes those retries safe.

![Activity](docs/screenshots/activity.png)

## Web UI: tokens in the browser

Where a single-page app keeps its tokens is a security decision, not a detail.

| Token | Where it lives | Why |
|---|---|---|
| Access token (15 min) | A JavaScript variable, in memory only | Never `localStorage`: any XSS bug could read it from there. |
| Refresh token (7 days) | `HttpOnly; SameSite=Strict` cookie, path `/api/v1/auth` | JavaScript can't read it at all (`document.cookie` is empty). Only sent to auth endpoints. |

- **Opt-in "web mode".** The app sends `X-Vault-Client: web`. Only then does the API use the cookie, so mobile and server clients keep body tokens. Browsers can't add custom headers to cross-site form posts, so this also blocks CSRF on top of `SameSite`.
- **Same origin, no CORS.** In development Vite proxies `/api` to ASP.NET, and in production both sit behind one reverse proxy. The API has no CORS policy at all, so there's nothing to misconfigure.
- **Silent refresh.** On a 401 the client refreshes once and retries, so token expiry is invisible to users. A page reload restores the session from the cookie.
- **Single-flight refresh.** Parallel 401s, or React StrictMode running effects twice, share **one** refresh call. Two concurrent refreshes would replay the same token, and the server's reuse detection would end the session.
- **Errors.** The UI switches on the stable `code`, shows friendly messages, and for server errors displays the `traceId` as a support reference.

![Login error](docs/screenshots/login-error.png)

## Design decisions

| Decision | Why |
|---|---|
| `Result<T>` instead of exceptions for business errors | Exceptions are slow and invisible in signatures. A `Result` forces every caller to handle failure. |
| `numeric(19,4)` for money, never `float` | Floating point cannot represent 0.10 exactly. Money must be exact. |
| DB `CHECK (balance >= 0)` as well as domain validation | Defence in depth: a code bug still cannot corrupt data. |
| UUID v7 primary keys | Time-ordered, so inserts append to the index instead of fragmenting it, and IDs aren't guessable like 1, 2, 3. |
| Testcontainers instead of in-memory DB | In-memory providers ignore constraints, transactions and SQL. Tests should fail where production would. |
| No MediatR / AutoMapper | Both moved to commercial licences in 2025. Plain code is also easier to read and debug. |
| Secrets in user-secrets / `.env`, both git-ignored | No credential ever lands in git history. |
| Ports bound to `127.0.0.1` | Dev databases aren't exposed to the local network. |
| `NuGetAudit` + warnings-as-errors | Builds fail on known-vulnerable packages and on sloppy code. |

## Roadmap

- [x] **Phase 1: Foundation.** Clean architecture, Problem Details, validation, health checks, OpenTelemetry, migrations, real-DB tests, CI
- [x] **Phase 2: Security.** Users, JWT + rotating refresh tokens with reuse detection, lockout, rate limiting, secure-by-default authorization, no IDOR, security headers, audit log
- [x] **Web UI.** React + TypeScript app: login/register, wallets, deposits; tokens kept out of JavaScript's reach
- [x] **Phase 3: Money movement & the double-spend bug.** Bug proven by a failing concurrent test, then fixed with ordered row locks. Append-only ledger, P2P transfers, idempotency keys, transaction history in the UI
- [ ] **Phase 4: Resilience & lag.** Flaky "bank/FX provider" with chaos mode, timeouts/retries/circuit breaker (Polly), outbox + background worker, Redis caching
- [ ] **Phase 5: Performance.** k6 load tests, find bottlenecks via traces, indexes and query tuning, before/after numbers
- [ ] **Phase 6: Ship it.** Containerised API, deployment, CD pipeline

### Known gaps (planned)
- Idempotency records are kept forever. A background job will expire them after 24 hours (Phase 4).
- Transaction history returns the newest 100 entries; cursor pagination comes with the performance work (Phase 5).
- Transfers are same-currency only. Cross-currency needs an FX rate provider, which is the flaky dependency of Phase 4.
