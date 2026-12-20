-- =============================================================================
-- PayPulse Fintech Core — PostgreSQL Row-Level Security (RLS) Policy Suite
-- Enables & FORCES RLS on ALL 6 tables with strict multi-tenant merchant isolation
-- and immutable append-only ledger enforcement.
-- =============================================================================

-- Helper functions reading per-session context set by PostgresRlsConnectionInterceptor
CREATE OR REPLACE FUNCTION app_is_platform_admin() RETURNS boolean
LANGUAGE sql STABLE AS $$
    SELECT COALESCE(NULLIF(current_setting('app.is_platform_admin', true), ''), 'false')::boolean;
$$;

CREATE OR REPLACE FUNCTION app_current_merchant_id() RETURNS uuid
LANGUAGE sql STABLE AS $$
    SELECT NULLIF(current_setting('app.current_merchant_id', true), '')::uuid;
$$;

-- =============================================================================
-- 1. TABLE: merchants
--    Tenants can ONLY read/update their own merchant record.
--    Only Platform Admin can insert or delete merchants.
-- =============================================================================
ALTER TABLE IF EXISTS "MerchantsSet" ENABLE ROW LEVEL SECURITY;
ALTER TABLE IF EXISTS "MerchantsSet" FORCE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS rls_merchants_select ON "MerchantsSet";
CREATE POLICY rls_merchants_select ON "MerchantsSet"
    FOR SELECT
    USING (app_is_platform_admin() OR "Id" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_merchants_insert ON "MerchantsSet";
CREATE POLICY rls_merchants_insert ON "MerchantsSet"
    FOR INSERT
    WITH CHECK (app_is_platform_admin());

DROP POLICY IF EXISTS rls_merchants_update ON "MerchantsSet";
CREATE POLICY rls_merchants_update ON "MerchantsSet"
    FOR UPDATE
    USING (app_is_platform_admin() OR "Id" = app_current_merchant_id())
    WITH CHECK (app_is_platform_admin() OR "Id" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_merchants_delete ON "MerchantsSet";
CREATE POLICY rls_merchants_delete ON "MerchantsSet"
    FOR DELETE
    USING (app_is_platform_admin());

-- =============================================================================
-- 2. TABLE: accounts
--    Merchants can ONLY see their own ledger accounts (MerchantId = current).
--    Platform clearing/fee accounts (MerchantId IS NULL) are visible ONLY to Platform Admin.
-- =============================================================================
ALTER TABLE IF EXISTS "AccountsSet" ENABLE ROW LEVEL SECURITY;
ALTER TABLE IF EXISTS "AccountsSet" FORCE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS rls_accounts_select ON "AccountsSet";
CREATE POLICY rls_accounts_select ON "AccountsSet"
    FOR SELECT
    USING (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_accounts_insert ON "AccountsSet";
CREATE POLICY rls_accounts_insert ON "AccountsSet"
    FOR INSERT
    WITH CHECK (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_accounts_update ON "AccountsSet";
CREATE POLICY rls_accounts_update ON "AccountsSet"
    FOR UPDATE
    USING (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id())
    WITH CHECK (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_accounts_delete ON "AccountsSet";
CREATE POLICY rls_accounts_delete ON "AccountsSet"
    FOR DELETE
    USING (false); -- Financial accounts are never hard-deleted (deactivate only)

-- =============================================================================
-- 3. TABLE: payments
--    Strict MerchantId isolation on SELECT, INSERT, and UPDATE; hard DELETE forbidden.
-- =============================================================================
ALTER TABLE IF EXISTS "PaymentsSet" ENABLE ROW LEVEL SECURITY;
ALTER TABLE IF EXISTS "PaymentsSet" FORCE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS rls_payments_select ON "PaymentsSet";
CREATE POLICY rls_payments_select ON "PaymentsSet"
    FOR SELECT
    USING (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_payments_insert ON "PaymentsSet";
CREATE POLICY rls_payments_insert ON "PaymentsSet"
    FOR INSERT
    WITH CHECK (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_payments_update ON "PaymentsSet";
CREATE POLICY rls_payments_update ON "PaymentsSet"
    FOR UPDATE
    USING (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id())
    WITH CHECK (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_payments_delete ON "PaymentsSet";
CREATE POLICY rls_payments_delete ON "PaymentsSet"
    FOR DELETE
    USING (false); -- Financial payment records are audit-immutable (use Refund instead)

-- =============================================================================
-- 4. TABLE: ledger_transactions (APPEND-ONLY IMMUTABLE + TENANT ISOLATED)
--    Merchants can ONLY see journal headers linked to their own accounts.
--    UPDATE and DELETE are unconditionally DENIED (USING false) for everyone!
-- =============================================================================
ALTER TABLE IF EXISTS "LedgerTransactionsSet" ENABLE ROW LEVEL SECURITY;
ALTER TABLE IF EXISTS "LedgerTransactionsSet" FORCE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS rls_ledger_tx_select ON "LedgerTransactionsSet";
CREATE POLICY rls_ledger_tx_select ON "LedgerTransactionsSet"
    FOR SELECT
    USING (
        app_is_platform_admin()
        OR EXISTS (
            SELECT 1
            FROM "LedgerEntriesSet" le
            INNER JOIN "AccountsSet" a ON a."Id" = le."AccountId"
            WHERE le."LedgerTransactionId" = "LedgerTransactionsSet"."Id"
              AND a."MerchantId" = app_current_merchant_id()
        )
    );

DROP POLICY IF EXISTS rls_ledger_tx_insert ON "LedgerTransactionsSet";
CREATE POLICY rls_ledger_tx_insert ON "LedgerTransactionsSet"
    FOR INSERT
    WITH CHECK (true);

DROP POLICY IF EXISTS rls_ledger_tx_no_update ON "LedgerTransactionsSet";
CREATE POLICY rls_ledger_tx_no_update ON "LedgerTransactionsSet"
    FOR UPDATE
    USING (false);

DROP POLICY IF EXISTS rls_ledger_tx_no_delete ON "LedgerTransactionsSet";
CREATE POLICY rls_ledger_tx_no_delete ON "LedgerTransactionsSet"
    FOR DELETE
    USING (false);

-- =============================================================================
-- 5. TABLE: ledger_entries (APPEND-ONLY IMMUTABLE + TENANT ISOLATED)
--    Merchants can ONLY read entries belonging to their own accounts.
--    UPDATE and DELETE are unconditionally DENIED (USING false) for everyone!
-- =============================================================================
ALTER TABLE IF EXISTS "LedgerEntriesSet" ENABLE ROW LEVEL SECURITY;
ALTER TABLE IF EXISTS "LedgerEntriesSet" FORCE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS rls_ledger_entries_select ON "LedgerEntriesSet";
CREATE POLICY rls_ledger_entries_select ON "LedgerEntriesSet"
    FOR SELECT
    USING (
        app_is_platform_admin()
        OR EXISTS (
            SELECT 1
            FROM "AccountsSet" a
            WHERE a."Id" = "LedgerEntriesSet"."AccountId"
              AND a."MerchantId" = app_current_merchant_id()
        )
    );

DROP POLICY IF EXISTS rls_ledger_entries_insert ON "LedgerEntriesSet";
CREATE POLICY rls_ledger_entries_insert ON "LedgerEntriesSet"
    FOR INSERT
    WITH CHECK (true);

DROP POLICY IF EXISTS rls_ledger_entries_no_update ON "LedgerEntriesSet";
CREATE POLICY rls_ledger_entries_no_update ON "LedgerEntriesSet"
    FOR UPDATE
    USING (false);

DROP POLICY IF EXISTS rls_ledger_entries_no_delete ON "LedgerEntriesSet";
CREATE POLICY rls_ledger_entries_no_delete ON "LedgerEntriesSet"
    FOR DELETE
    USING (false);

-- =============================================================================
-- 6. TABLE: idempotency_records
--    Strictly scoped by MerchantId so no tenant can read or replay another tenant's keys.
-- =============================================================================
ALTER TABLE IF EXISTS "IdempotencyRecordsSet" ENABLE ROW LEVEL SECURITY;
ALTER TABLE IF EXISTS "IdempotencyRecordsSet" FORCE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS rls_idempotency_select ON "IdempotencyRecordsSet";
CREATE POLICY rls_idempotency_select ON "IdempotencyRecordsSet"
    FOR SELECT
    USING (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_idempotency_insert ON "IdempotencyRecordsSet";
CREATE POLICY rls_idempotency_insert ON "IdempotencyRecordsSet"
    FOR INSERT
    WITH CHECK (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_idempotency_update ON "IdempotencyRecordsSet";
CREATE POLICY rls_idempotency_update ON "IdempotencyRecordsSet"
    FOR UPDATE
    USING (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id())
    WITH CHECK (app_is_platform_admin() OR "MerchantId" = app_current_merchant_id());

DROP POLICY IF EXISTS rls_idempotency_delete ON "IdempotencyRecordsSet";
CREATE POLICY rls_idempotency_delete ON "IdempotencyRecordsSet"
    FOR DELETE
    USING (app_is_platform_admin());
