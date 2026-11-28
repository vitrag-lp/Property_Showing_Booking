# Property Showing Booking API

A production-oriented ASP.NET Core 10 / .NET 10 API for booking property showing slots. It is designed around one hard invariant: **a showing slot can never be oversold, even under concurrent requests**, while remaining idempotent and horizontally scalable.

- **Stack:** .NET 10, ASP.NET Core Minimal APIs, EF Core 10, PostgreSQL 17, Redis 7 (optional), HybridCache, Serilog, FluentValidation, xUnit, Testcontainers, k6.
- **Correctness:** atomic guarded seat reservation, partial unique index for active bookings, transactional state transitions, idempotent booking creation.
- **Scale:** stateless API replicas behind an nginx gateway, pooled DbContexts, PostgreSQL connection pooling, version-keyed distributed read cache.

---

## Architecture

```
                         ┌──────────────────────┐
                         │  Client / k6 / SPA   │
                         └──────────┬───────────┘
                                    │ HTTP
                         ┌──────────▼───────────┐
                         │  nginx gateway       │
                         │  (load balancing)    │
                         └──────────┬───────────┘
                                    │
              ┌─────────────────────┼─────────────────────┐
              │                     │                     │
       ┌──────▼──────┐       ┌──────▼──────┐       ┌──────▼──────┐
       │  API        │       │  API        │       │  API        │
       │  replica 1  │       │  replica 2  │       │  replica N  │
       └──────┬──────┘       └──────┬──────┘       └──────┬──────┘
              │                     │                     │
              └─────────────────────┼─────────────────────┘
                                    │
                  ┌─────────────────┴─────────────────┐
                  │                                   │
          ┌───────▼────────┐                  ┌───────▼────────┐
          │  PostgreSQL 17 │                  │  Redis 7       │
          │  source of     │                  │  list cache +  │
          │  truth         │                  │  cache version │
          └────────────────┘                  └────────────────┘
```

### Layers

| Project | Responsibility |
|---|---|
| `PropertyShowingBooking.Domain` | Entities, invariants, booking state machine, domain exceptions. No infrastructure dependencies. |
| `PropertyShowingBooking.Application` | Contracts, validators, service interfaces, `SlotService`, `BookingService`, idempotency hashing. |
| `PropertyShowingBooking.Infrastructure` | EF Core mappings, repositories, atomic SQL, transactions, migrations, caching, Redis. |
| `PropertyShowingBooking.Api` | Minimal API endpoints, ProblemDetails mapping, auth, rate limiting, health checks, Swagger. |
| `tests/...UnitTests` | Pure domain/validator tests. |
| `tests/...IntegrationTests` | Full HTTP pipeline against real PostgreSQL (Testcontainers or external DB). |

---

## Domain rules

### Showing slot

- `StartsAt` must be in the future.
- `DurationMinutes` is between **15 and 120**.
- `Capacity` is between **1 and 20**.
- `BookedSeats` is always `0 <= bookedSeats <= capacity` (database check constraint).

### Booking

- `PartySize` is between **1 and 6**.
- A renter (normalized email) may have at most **one active (`Confirmed`) booking per slot**. Cancelled/Attended/NoShow rows do not block re-booking.
- Email normalization is case-insensitive and trims whitespace.

### State machine

| Current | Target | Who | When | Notes |
|---|---|---|---|---|
| `Confirmed` | `Cancelled` | owner or renter | before `StartsAt` | Requires a non-empty reason. Seats are released. |
| `Confirmed` | `Attended` | owner only | at/after `StartsAt` | Seats stay consumed. |
| `Confirmed` | `NoShow` | owner only | at/after `StartsAt` | Seats stay consumed. |
| `Cancelled` / `Attended` / `NoShow` | any | — | — | Final states; rejected with `booking_final_state`. |

Every transition writes an immutable row to `booking_history` (previous status, new status, actor, reason, timestamp).

---

## Concurrency and correctness

### 1. Atomic seat reservation (no oversell)

Booking creation runs inside a single database transaction:

1. Validate the slot and renter (advisory pre-checks).
2. Insert the booking row.
3. Reserve seats with one guarded statement:

```sql
UPDATE showing_slots
SET booked_seats = booked_seats + @partySize,
    updated_at = now()
WHERE id = @slotId
  AND booked_seats + @partySize <= capacity
  AND starts_at > now();
```

The statement must affect exactly one row. PostgreSQL serializes the row update; if the capacity or time window is no longer valid, it affects zero rows and the whole transaction is rolled back. The pre-checks are only for fast, friendly errors — **the guarded update is authoritative**.

### 2. One active booking per renter and slot

A partial unique index is the final arbiter:

```sql
CREATE UNIQUE INDEX ix_bookings_slot_email_active
ON bookings (slot_id, normalized_renter_email)
WHERE status = 'Confirmed';
```

Concurrent duplicate bookings race on this index; the loser gets a unique violation, which is translated to `409 duplicate_active_booking` and rolled back. The booking row is inserted **before** seats are reserved, so a duplicate cannot consume seats.

### 3. Idempotent booking creation

Clients may send `Idempotency-Key` (max 128 chars). The key is claimed with:

```sql
INSERT INTO idempotency_records ("key", request_hash, created_at)
VALUES (...)
ON CONFLICT ("key") DO NOTHING;
```

- The winner performs the booking and stores the serialized `201` response in the same transaction.
- Other requests with the same key and same request hash replay the stored response with `Idempotency-Replayed: true`.
- Same key + different payload → `409 idempotency_key_reuse`.
- Same key while the winner is still in flight → `409 idempotency_in_progress` (safe to retry).
- Failed bookings are rolled back, including the key claim, so a retry can succeed.

### 4. Cancellation race

Cancellation updates the booking status conditionally and releases seats in the same transaction:

```sql
UPDATE showing_slots
SET booked_seats = GREATEST(booked_seats - @partySize, 0),
    updated_at = now()
WHERE id = @slotId;
```

A concurrent booking either sees the seats before release (`409`) or after commit (`201`). Both outcomes are correct, and the `booked_seats` counter always matches the active bookings.

### 5. Read caching

- List responses are cached with HybridCache (local + Redis) under a versioned key: `psb:slots:list:v{version}:{hash}`.
- Any write increments the distributed version key (`psb:slots:cache:version`), invalidating all list variants without deleting keys individually.
- Cache TTLs: distributed `15s`, local `5s` (configurable).
- Redis is optional. If disabled, an in-memory version store is used. For multi-replica deployments, enable Redis so all replicas observe invalidations.
- Cache failures never fail a request; reads fall back to PostgreSQL.

### 6. Scale notes

- `AddDbContextPool` with a pool size of `512` per replica.
- PostgreSQL connection pool is configured per replica (`Maximum Pool Size`, default `64`). Keep `pool_size × replicas` below PostgreSQL `max_connections`, or put PgBouncer in front.
- API replicas are stateless; sessions, idempotency, and counters live in PostgreSQL/Redis.
- In-app rate limiting is per instance. Put global/per-tenant limits at the gateway as well.

---

## API

Base path: `/api/v1`. JSON is camelCase; enums are strings. Errors use RFC 7807 ProblemDetails with a machine-readable `code` extension.

| Method | Path | Purpose |
|---|---|---|
| `POST` | `/slots` | Create a showing slot (owner). |
| `GET` | `/slots` | List slots filtered by `propertyId`, `from`, `to`; paginated. |
| `POST` | `/slots/{slotId}/bookings` | Atomically book seats; optional `Idempotency-Key`. |
| `POST` | `/bookings/{bookingId}/transitions` | Cancel / mark Attended / NoShow. |
| `GET` | `/bookings/{bookingId}/history` | Immutable audit trail. |
| `GET` | `/health/live` | Liveness (no dependencies). |
| `GET` | `/health/ready` | Readiness (PostgreSQL, Redis if enabled). |
| `GET` | `/swagger` | OpenAPI UI (enabled by config). |

### Create a slot

```bash
curl -sS -X POST http://localhost:8080/api/v1/slots \
  -H "Content-Type: application/json" \
  -d '{
    "propertyId": "prop-123",
    "startsAt": "2030-01-01T10:00:00Z",
    "durationMinutes": 30,
    "capacity": 4
  }'
```

### List slots

```bash
curl -sS "http://localhost:8080/api/v1/slots?propertyId=prop-123&page=1&pageSize=20"
```

`page` defaults to `1`; `pageSize` defaults to `20` and is capped at `100`.

### Book seats (idempotent)

Replace `SLOT_ID` with the `id` returned by `POST /slots`:

```bash
SLOT_ID="00000000-0000-0000-0000-000000000000"
curl -sS -X POST "http://localhost:8080/api/v1/slots/$SLOT_ID/bookings" \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: 7f1c9d0e-2b7a-4f2f-9d6a-1c3b5e7f9a11" \
  -d '{"renterEmail":"renter@example.com","partySize":2}'
```

Response: `201 Created` with `Idempotency-Replayed: false`. Retrying with the same key and body returns the original response with `Idempotency-Replayed: true`.

### Transition a booking

Replace `BOOKING_ID` with the `id` returned by the booking call:

```bash
BOOKING_ID="00000000-0000-0000-0000-000000000000"
curl -sS -X POST "http://localhost:8080/api/v1/bookings/$BOOKING_ID/transitions" \
  -H "Content-Type: application/json" \
  -d '{"to":"Cancelled","reason":"Schedule changed","actor":"renter"}'
```

`actor` is `owner` or `renter`. When authentication is enabled, the actor is derived from JWT role claims and the client-supplied value is ignored.

### History

```bash
curl -sS "http://localhost:8080/api/v1/bookings/$BOOKING_ID/history"
```

### Common error codes

| HTTP | `code` | Meaning |
|---|---|---|
| 400 | `validation_error` | FluentValidation failure (`errors` dictionary included). |
| 400 | `invalid_target_status`, `invalid_actor`, `reason_required` | Domain validation. |
| 404 | `slot_not_found`, `booking_not_found` | Unknown resource. |
| 409 | `slot_capacity_exceeded` | Pre-check: not enough seats. |
| 409 | `slot_unavailable` | Atomic update lost the race (full or started). |
| 409 | `slot_started` | Slot already started. |
| 409 | `duplicate_active_booking` | Renter already has a confirmed booking. |
| 409 | `cancellation_window_closed` | Cancellation after start. |
| 409 | `slot_not_started` | Attended/NoShow before start. |
| 409 | `actor_not_allowed` | Wrong actor for the transition. |
| 409 | `booking_final_state` | Final state cannot transition. |
| 409 | `idempotency_key_reuse`, `idempotency_in_progress` | Idempotency conflicts. |
| 403 | `authentication_required`, `actor_role_missing` | Auth is enabled but the principal/role is missing. |
| 429 | `rate_limit_exceeded` | In-app rate limit hit. |
| 500 | `internal_error` | Unhandled exception; details are hidden outside Development. |
| 503 | `database_unavailable` | Transient PostgreSQL failure or pool exhaustion; retry after the `Retry-After` header. |
| 504 | `timeout` | Request timeout (retry with the same idempotency key). |

---

## Configuration

Configuration is standard ASP.NET Core (`appsettings.json` + environment variables). Use `__` for nesting.

| Key | Default | Description |
|---|---|---|
| `ConnectionStrings__Postgres` | — | Required Npgsql connection string. |
| `Database__AutoMigrate` | `false` | Apply EF migrations at startup. Use a job in production. |
| `Database__CommandTimeoutSeconds` | `30` | EF command timeout. |
| `Database__ContextPoolSize` | `512` | EF `DbContext` pool size per replica. |
| `DB_POOL_SIZE` | `64` | Compose-only Npgsql `Maximum Pool Size` per replica. |
| `DB_MIN_POOL_SIZE` | `10` | Compose-only Npgsql `Minimum Pool Size` per replica. |
| `POSTGRES_MAX_CONNECTIONS` | `300` | Compose-only Postgres `max_connections`; keep it above `DB_POOL_SIZE × replicas`. |
| `Redis__Enabled` | `false` | Enable Redis-backed cache version store. |
| `Redis__ConnectionString` | `localhost:6379` | Redis endpoint. |
| `Redis__InstanceName` | `psb:` | Redis key prefix. |
| `Cache__ListTtlSeconds` | `15` | Distributed list cache TTL. |
| `Cache__LocalTtlSeconds` | `5` | In-process cache TTL. |
| `RateLimiting__Enabled` | `true` | Enable in-app rate limiting. |
| `RateLimiting__Global__PermitLimit` | `20000` | Global requests per window per partition. |
| `RateLimiting__Reads__PermitLimit` | `10000` | List endpoint limit. |
| `RateLimiting__Bookings__PermitLimit` | `2000` | Booking/transition limit (10s window). |
| `Security__AuthEnabled` | `false` | Require JWT authentication and role policies. |
| `Security__AllowClientActorFallback` | `false` | Allow `actor` in the request body when unauthenticated. **Demo only.** |
| `Jwt__Issuer`, `Jwt__Audience` | — | JWT validation. |
| `Jwt__SigningKey` | — | HS256 key, at least 32 bytes. |
| `Jwt__Authority` | — | OIDC authority (alternative to a local signing key). |
| `Jwt__RequireHttpsMetadata` | `true` | Require HTTPS for OIDC metadata. |
| `Cors__AllowedOrigins__0` | — | Allowed CORS origin (repeat with `__1`, …). |
| `Swagger__Enabled` | `false` (Development: `true`) | Expose Swagger UI. |
| `Api__UseHttpsRedirection` | `false` | Enable HTTPS redirection/HSTS when TLS is terminated by the app. |

---

## Run with Docker Compose

```bash
cp .env.example .env
# Edit .env and set a strong POSTGRES_PASSWORD.
docker compose up -d --build
docker compose ps
```

The gateway is published on `http://localhost:8080`. The first API start applies migrations (`Database__AutoMigrate=true`).

Smoke test:

```bash
curl -sS http://localhost:8080/health/live
curl -sS http://localhost:8080/health/ready
curl -sS "http://localhost:8080/api/v1/slots?page=1&pageSize=20"
```

### Horizontal scaling

The `api` service has no host port; the `gateway` (nginx) is the entry point. Start once to apply migrations, then scale:

```bash
docker compose up -d            # first replica applies migrations
docker compose up -d --scale api=4
docker compose restart gateway   # re-resolve the api replicas
```

`docker compose ps` should show four API containers. Requests are balanced round-robin across them.

The default pool sizing (`DB_POOL_SIZE=64`, `POSTGRES_MAX_CONNECTIONS=300`) supports up to four API replicas (256 connections). For more replicas, lower `DB_POOL_SIZE` or put PgBouncer in front of PostgreSQL.

> `docker compose run` reconciles the `api` service back to its default scale of 1. When load-testing a scaled deployment, run k6 directly on the Compose network instead:
>
> ```bash
> docker run --rm --network property-showing-booking_backend \
>   -e BASE_URL=http://gateway \
>   -v "$PWD/load-tests:/scripts:ro" \
>   grafana/k6:0.54.0 run /scripts/booking-burst.js
> ```
>
> On PowerShell, use `-v "${PWD}\load-tests:/scripts:ro"`.

> **Demo security:** `.env.example` sets `AUTH_ENABLED=false` and `ALLOW_CLIENT_ACTOR_FALLBACK=true` so the API can be exercised without an identity provider. For anything real, set `AUTH_ENABLED=true`, configure `Jwt__*`, and set `ALLOW_CLIENT_ACTOR_FALLBACK=false`.

### Useful commands

```bash
docker compose logs -f api gateway
docker compose exec postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
docker compose down          # keep data
docker compose down -v       # wipe Postgres and Redis data
```

---

## Run locally

Prerequisites: .NET 10 SDK, PostgreSQL 17, optional Redis 7.

```bash
export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=property_showing;Username=psb;Password=..."
export Database__AutoMigrate=true
export ASPNETCORE_ENVIRONMENT=Development
dotnet run --project src/PropertyShowingBooking.Api
```

Swagger: `http://localhost:5080/swagger` (see `launchSettings.json`). In Development, auth and rate limiting are disabled and client actor fallback is enabled.

---

## Tests

```bash
# Unit tests (68)
dotnet test tests/PropertyShowingBooking.UnitTests

# Integration tests (45) — Testcontainers starts PostgreSQL automatically
dotnet test tests/PropertyShowingBooking.IntegrationTests
```

Integration tests cover:

- Slot creation/list validation, filtering, pagination, cache invalidation.
- Booking success, capacity, duplicate active booking, idempotency replay/reuse.
- Transitions: cancel by owner/renter, cancellation window, Attended/NoShow rules, final states, history.
- Concurrency: last-seat oversell race, party-size capacity race, duplicate-booking race, cancellation-vs-booking race, concurrent same-key idempotency.

### Integration tests against an external PostgreSQL

If Docker-in-Docker/Testcontainers is unavailable, point the suite at an existing database:

```bash
docker network create psb-test-net
docker run -d --name psb-test-pg --network psb-test-net \
  -e POSTGRES_USER=psb \
  -e POSTGRES_PASSWORD=psb_test_password_123 \
  -e POSTGRES_DB=property_showing_tests \
  postgres:17-alpine

docker run --rm --network psb-test-net \
  -v "D:\Project\test\Property_Showing_Booking:/src" -w /src \
  -e TEST_POSTGRES_CONNECTION="Host=psb-test-pg;Port=5432;Database=property_showing_tests;Username=psb;Password=psb_test_password_123" \
  mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet test tests/PropertyShowingBooking.IntegrationTests --nologo
```

---

## Load tests (k6)

Scenarios live in `load-tests/`. They run inside the Compose network so `BASE_URL=http://gateway` works without publishing extra ports.

| Script | Goal | Default load | Success criteria |
|---|---|---|---|
| `read-heavy.js` | Cached list throughput/latency | 50 VUs, 30s, 100 slots | p95 < 250 ms, p99 < 500 ms, <1% failures |
| `booking-burst.js` | Last-seat oversell race | 200 VUs, 5 slots × 20 seats | exactly 100 `201`, 100 `409`, every slot within capacity |
| `idempotency.js` | Same key, 100 concurrent requests | 100 VUs, same key/email | all `201`, exactly one original, final `bookedSeats == 1` |
| `cancellation-race.js` | Cancel vs re-book race | 10 VUs × 5 iterations | cancel `200`, re-book `201`/`409`, counters consistent |

Run via Compose:

```bash
docker compose --profile loadtest run --rm k6 run /scripts/read-heavy.js
docker compose --profile loadtest run --rm k6 run /scripts/booking-burst.js
docker compose --profile loadtest run --rm k6 run /scripts/idempotency.js
docker compose --profile loadtest run --rm k6 run /scripts/cancellation-race.js
```

Override defaults:

```bash
docker compose --profile loadtest run --rm \
  -e VUS=800 -e SLOTS=10 -e CAPACITY=20 \
  k6 run /scripts/booking-burst.js
```

Capacity is limited to **1–20** per slot by the domain; scale the burst with `SLOTS`, not `CAPACITY`.

Or run k6 on the host:

```bash
BASE_URL=http://localhost:8080 k6 run load-tests/booking-burst.js
```

> For raw capacity tests, set `RATE_LIMITING_ENABLED=false` in `.env` and recreate the API (`docker compose up -d api`). The default booking limit is 2,000 requests per 10 seconds per client IP, and the read limit is 10,000 per second per IP.

### Interpreting the burst test

- `booking_created` must equal `SLOTS × CAPACITY`; `booking_conflict` must equal `VUS - SLOTS × CAPACITY`.
- `booking_unexpected` must be zero (no 5xx, no 400s).
- `teardown` re-reads the slot list and verifies total `bookedSeats == SLOTS × CAPACITY` and no slot exceeds its own capacity.
- A nonzero `booking_unexpected` or a final seat mismatch means the atomic reservation or rollback path is broken.
- The burst latency gate is `p95 < 5s` for a cold 200-VU start; correctness counters are the hard gate. Sustained read throughput is covered by `read-heavy.js`.

---

## Production checklist

- [ ] `Security__AuthEnabled=true` with a real JWT/OIDC issuer; `AllowClientActorFallback=false`.
- [ ] TLS terminated at the gateway; restrict `ForwardedHeaders` to trusted proxies (the sample trusts all).
- [ ] Disable Swagger (`SWAGGER_ENABLED=false`) or put it behind authentication.
- [ ] Do not publish PostgreSQL/Redis ports; keep them on the backend network only.
- [ ] Restrict CORS to trusted origins (`CORS_ORIGIN`).
- [ ] `Database__AutoMigrate=false`; run migrations as a single deployment job (or use an advisory lock).
- [ ] Size PostgreSQL pools: `Maximum Pool Size × replicas` within `max_connections`, or use PgBouncer.
- [ ] Enable Redis for multi-replica cache invalidation; monitor hit rate and evictions.
- [ ] Add gateway-level rate limits (per IP/user/tenant); in-app limits are per instance.
- [ ] Ship Serilog to a durable sink; add OpenTelemetry traces/metrics and alert on 5xx, p99, pool saturation, and deadlocks.
- [ ] Schedule cleanup of `idempotency_records` older than the retry window.
- [ ] Back up PostgreSQL; test restore; monitor replication lag.
- [ ] Load test at your target concurrency with production-like DB/network settings.

---

## Project layout

```
.
├─ src/
│  ├─ PropertyShowingBooking.Domain/          # entities, rules, state machine
│  ├─ PropertyShowingBooking.Application/     # contracts, validators, services
│  ├─ PropertyShowingBooking.Infrastructure/  # EF Core, SQL, cache, migrations
│  └─ PropertyShowingBooking.Api/             # endpoints, middleware, security
├─ tests/
│  ├─ PropertyShowingBooking.UnitTests/
│  └─ PropertyShowingBooking.IntegrationTests/
├─ load-tests/                                # k6 scenarios + shared helpers
├─ deploy/nginx.conf                          # gateway config
├─ Dockerfile
├─ docker-compose.yml
├─ .env.example
└─ PropertyShowingBooking.slnx
```
