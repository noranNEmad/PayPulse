# PayPulse Fintech Security Review Rules

When reviewing Pull Requests for PayPulse (.NET 10 + React + PostgreSQL + Redis + Paymob/Stripe), specifically audit for these high-severity financial vulnerabilities:

1. **Row-Level Security (RLS) & Multi-Tenant Isolation**
   - Flag any use of `.IgnoreQueryFilters()` outside `DoubleEntryLedgerService`, `TenantContextMiddleware`, or `PayPulseSeeder`.
   - Ensure every new entity containing merchant financial data has both an EF Core `HasQueryFilter` in `PayPulseDbContext` and `ENABLE / FORCE ROW LEVEL SECURITY` in `sql/001_enable_rls.sql`.
   - Verify `TenantContextMiddleware` never grants `PlatformAdmin` to unauthenticated requests in Production.

2. **Double-Entry Ledger Integrity & Immutability**
   - Flag any code attempting to `UPDATE` or `DELETE` `LedgerTransaction` or `LedgerEntry` rows (all reversals must be balanced contra entries).
   - Ensure every ledger journal calls `ValidateBalance()` before persistence and uses `decimal` (never `double`/`float`) for monetary arithmetic.

3. **Webhook & Cryptographic Security**
   - Verify Paymob webhooks validate the 20-field HMAC-SHA512 using `CryptographicOperations.FixedTimeEquals` and fail closed if `Paymob:HmacSecret` is missing in live mode.
   - Ensure simulator/test endpoints (like `/simulate-webhook`) are strictly gated to `IsDevelopment()`.
   - Verify webhook handlers are idempotent so replayed callbacks never double-credit a merchant.

4. **Idempotency & Concurrency**
   - Verify `IdempotencyMiddleware` scopes cache keys by tenant (`MerchantId`) so one merchant cannot read or poison another merchant's cached responses.
   - Ensure distributed locks are always released in a `finally` block.

5. **Secrets & Container Hardening**
   - Flag any hardcoded live API keys (`sk_live_`, `egy_sk_`, HMAC secrets, DB passwords).
   - Ensure Dockerfiles run as non-root users (`USER $APP_UID` / `USER 101`) and never copy `.env` or secrets into build contexts.
