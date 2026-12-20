-- =============================================================================
-- PayPulse Fintech Core — Performance & RLS Composite Indexes (PostgreSQL)
-- Prevents full-table scans on paginated feeds, dashboard aggregations,
-- webhook lookups, and Row-Level Security EXISTS subqueries.
-- =============================================================================

-- 1. Payments: paginated merchant history, status KPIs, external gateway lookup
CREATE INDEX IF NOT EXISTS ix_payments_merchant_created
    ON "PaymentsSet" ("MerchantId", "CreatedAtUtc" DESC);

CREATE INDEX IF NOT EXISTS ix_payments_merchant_status_created
    ON "PaymentsSet" ("MerchantId", "Status", "CreatedAtUtc" DESC);

CREATE INDEX IF NOT EXISTS ix_payments_external_ref
    ON "PaymentsSet" ("ExternalReference")
    WHERE "ExternalReference" IS NOT NULL;

-- 2. Accounts: fast tenant + role + currency settlement resolution & RLS
CREATE INDEX IF NOT EXISTS ix_accounts_merchant_role_currency
    ON "AccountsSet" ("MerchantId", "Role", "Currency");

-- 3. LedgerTransactions: reverse-chronological paginated journal & payment link
CREATE INDEX IF NOT EXISTS ix_ledger_tx_posted_desc
    ON "LedgerTransactionsSet" ("PostedAtUtc" DESC);

CREATE INDEX IF NOT EXISTS ix_ledger_tx_related_payment
    ON "LedgerTransactionsSet" ("RelatedPaymentId")
    WHERE "RelatedPaymentId" IS NOT NULL;

-- 4. LedgerEntries: prevents N+1 lookups, accelerates Trial Balance SUM & RLS EXISTS
CREATE INDEX IF NOT EXISTS ix_ledger_entries_tx_type
    ON "LedgerEntriesSet" ("LedgerTransactionId", "Type");

CREATE INDEX IF NOT EXISTS ix_ledger_entries_account_id
    ON "LedgerEntriesSet" ("AccountId");

CREATE INDEX IF NOT EXISTS ix_ledger_entries_type_amount
    ON "LedgerEntriesSet" ("Type") INCLUDE ("Amount");

-- 5. IdempotencyRecords: tenant isolation + TTL background cleanup
CREATE INDEX IF NOT EXISTS ix_idempotency_merchant_expires
    ON "IdempotencyRecordsSet" ("MerchantId", "ExpiresAtUtc");
