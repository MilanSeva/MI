-- =============================================================================
-- Migration : Make ProductInventoryHistory an append-only stock ledger
-- Database  : SQLite (MahantInventory.db)
-- Date      : 2026-11-04
--
-- Adds:
--   Change : the stock movement (+ in, - out). Quantity remains the balance after it.
--   Note   : why the stock changed (sale, purchase, adjustment reason, ...).
--
-- The app applies this automatically on startup (Infrastructure/Data/SchemaUpgrader.cs),
-- so running it by hand is only needed for a database the app hasn't opened yet.
--
-- Usage     : sqlite3 MahantInventory.db < Scripts/20261104_InventoryHistoryChangeNote.sql
-- NOT idempotent: SQLite has no ADD COLUMN IF NOT EXISTS; running it twice fails
-- with "duplicate column name", which is harmless.
-- =============================================================================

ALTER TABLE "ProductInventoryHistory" ADD COLUMN "Change" NUMERIC(10, 2);
ALTER TABLE "ProductInventoryHistory" ADD COLUMN "Note" VARCHAR(500);
