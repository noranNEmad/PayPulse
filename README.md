# PayPulse

Production-grade Fintech Core, Payments Engine, and Double-Entry Ledger Platform built with **.NET 10 Clean Architecture**, **React 18**, **TypeScript**, **Tailwind CSS v4**, **PostgreSQL (RLS)**, **Redis**, **Stripe**, and **Paymob Accept (Egypt)**.

## Live Demo

- **Dashboard:** https://paypulse.runasp.net/
- **API Reference (Scalar OpenAPI):** https://paypulse.runasp.net/scalar/v1
- **Health Check:** https://paypulse.runasp.net/api/health

## Key Features

### Fintech Core & Architecture
- **.NET 10 Clean Architecture**: Separated into `Domain`, `Application` (CQRS + MediatR + FluentValidation), `Infrastructure`, and `API` (Minimal APIs + Scalar OpenAPI).
- **Double-Entry General Ledger**: Immutable journal entries enforcing strict accounting balance (`Total Debits == Total Credits`). Every settled payment posts a 3-legged balanced entry across Bank Clearing, Merchant Available Balance, and Platform Fee Revenue. Refunds post balanced contra reversals without deleting history.
- **Multi-Currency Isolation**: Automatic per-currency chart of accounts (`USD`, `EGP`, `SAR`, `AED`).
- **Idempotency Shield**: `Idempotency-Key` middleware backed by **Redis** (`StackExchange.Redis`) with distributed locking and an in-memory fallback for zero-config local dev. Prevents duplicate charges and race conditions with tenant-scoped cache keys.

### Payment Gateways
- **Paymob Accept Integration (Intention API v1)**: Supports Cards (3DS) and Mobile Wallets (Vodafone Cash) with official 20-field **HMAC-SHA512** webhook signature verification (`CryptographicOperations.FixedTimeEquals`), idempotent callbacks, and fail-closed secret handling. Includes a dev-only webhook simulator.
- **Stripe Integration**: Supports real `Stripe.net` PaymentIntents when configured or a smart local Sandbox Simulator.

### Security & Multi-Tenant Isolation
- **Row-Level Security (RLS) on All 6 Tables**: Enforced in two layers — **EF Core Global Query Filters + SaveChanges write guards** and native **PostgreSQL `ENABLE / FORCE ROW LEVEL SECURITY`** ([sql/001_enable_rls.sql](sql/001_enable_rls.sql)).
- **Append-Only Ledger Protection**: `UPDATE` and `DELETE` on `LedgerTransactionsSet` and `LedgerEntriesSet` are unconditionally blocked; hard deletes on payments and accounts are denied.
- **Production Auth Guards**: `TenantContextMiddleware` resolves tenant scope via `X-Merchant-Api-Key` and requires `X-Admin-Api-Key` (timing-safe comparison) for platform admin access outside Development.
- **CI Security Pipeline**: Automated GitHub Actions ([.github/workflows/security.yml](.github/workflows/security.yml)) running **Gitleaks**, **GitHub CodeQL** (`csharp` & `javascript-typescript`), and **Aqua Security Trivy** (NuGet, npm, Dockerfiles), plus optional **Claude Code Security Review** ([.github/workflows/security-review.yml](.github/workflows/security-review.yml)).

### Performance & Scale
- **Composite Indexes**: EF Core indexes + PostgreSQL migration script ([sql/002_performance_indexes.sql](sql/002_performance_indexes.sql)) tailored for paginated feeds, gateway lookups, and RLS subqueries.
- **Zero N+1 & DB-Side Aggregations**: Paginated endpoints (`?page=&pageSize=&status=`) batch-load only referenced related entities; Trial Balance integrity runs via DB-side `SumAsync` / `CountAsync`.
- **Tenant-Scoped Caching**: Read cache for dashboard metrics with automatic prefix invalidation on every payment, refund, webhook, or merchant onboarding.
- **Frontend Craft**: Swiss/Mercury-inspired ledger UI with pure CSS shimmer skeleton loaders, `IBM Plex Sans` + `IBM Plex Mono` (`tabular-nums`), and Vite manual vendor chunking.

## Project Structure

```text
PayPulse/
├── src/
│   ├── PayPulse.Domain/          # Entities, enums, domain exceptions (pure C#)
│   ├── PayPulse.Application/     # CQRS handlers, validators, interfaces, PagedResult
│   ├── PayPulse.Infrastructure/  # EF Core, Double-Entry Ledger, Redis, Stripe, Paymob, RLS
│   └── PayPulse.API/             # Minimal APIs, Middleware, Scalar OpenAPI docs
├── client/                       # React 18 + Vite + TypeScript + Tailwind CSS v4
├── sql/
│   ├── 001_enable_rls.sql        # PostgreSQL Row-Level Security policies (6 tables)
│   └── 002_performance_indexes.sql
├── .github/workflows/            # CI Build, Free Security Pipeline (CodeQL/Trivy/Gitleaks)
├── Dockerfile                    # Multi-stage Alpine .NET 10 (non-root)
├── client/Dockerfile             # Multi-stage Node 20 Alpine -> Nginx unprivileged
└── docker-compose.yml            # PostgreSQL 16 + Redis 7 + API + Web
```

## Quick Start

### Option 1: Local Development (Zero external setup required)

```powershell
# 1. Run .NET 10 API (http://localhost:5003 | Scalar Docs: /scalar/v1)
dotnet run --project src/PayPulse.API

# 2. Run React Dashboard (http://localhost:5173)
cd client
npm install
npm run dev
```

On first launch, PayPulse seeds 3 demo merchants and balanced USD ledger entries automatically, and runs Stripe and Paymob in Sandbox Simulator mode until live/test keys are configured.

### Option 2: Docker Compose (PostgreSQL + Redis + API + Nginx Web)

```powershell
docker compose up --build
```

- Dashboard: `http://localhost:5173`
- API & Scalar Docs: `http://localhost:5003/scalar/v1`
- PostgreSQL 16 (with RLS & indexes auto-loaded): `localhost:5432`
- Redis 7: `localhost:6379`

## Configuration (Optional Live Gateways)

Configure via environment variables or `dotnet user-secrets` (never commit real secrets):

```json
{
  "Security": {
    "AdminApiKey": ""
  },
  "ConnectionStrings": {
    "Redis": ""
  },
  "Stripe": {
    "SecretKey": ""
  },
  "Paymob": {
    "BaseUrl": "https://accept.paymob.com",
    "SecretKey": "",
    "PublicKey": "",
    "HmacSecret": "",
    "CardIntegrationId": "",
    "WalletIntegrationId": "",
    "NotificationUrl": "",
    "RedirectionUrl": "http://localhost:5173/?paymob_return=true"
  }
}
```

## License

MIT
