-- =============================================================================
-- Migration : Audit log (who changed what, sign-ins, user management)
-- Database  : SQLite (MahantInventory.db)
-- Date      : 2026-12-15
-- Requires  : Scripts/20261215_UserPermissions.sql (Permissions / RolePermissions tables)
--
-- Adds:
--   AuditLogs     : one row per tracked event, never edited
--                   * Data           : create / update / delete of business records, with
--                                      field-level old and new values (Changes, JSON)
--                   * Security       : sign-in, failed / blocked sign-in, sign-out, MFA set-up,
--                                      own password change
--                   * UserManagement : what an Admin did to a user (create, role, status,
--                                      password reset, MFA reset, permissions)
--   AuditLog.View : permission to open the Audit Log page. Admins hold it implicitly;
--                   an Admin grants it to other users one by one (it is no role's default).
--
-- Retention : rows older than appsettings "AuditLog:RetentionDays" (default 365, 0 = keep all)
--             are deleted daily by the app.
--
-- The app applies this automatically on startup (Infrastructure/Data/SchemaUpgrader.cs and
-- SeedScripts/PermissionSeeder.cs), so running it by hand is only needed for a database the
-- app hasn't opened yet.
--
-- Usage     : sqlite3 MahantInventory.db < Scripts/20261215_AuditLog.sql
-- Idempotent: safe to run more than once (IF NOT EXISTS / INSERT OR IGNORE).
-- =============================================================================

PRAGMA foreign_keys = ON;

BEGIN TRANSACTION;

-- -----------------------------------------------------------------------------
-- Table: AuditLogs
-- Timestamp is UTC, stored the way EF Core stores DateTime ("yyyy-MM-dd HH:mm:ss.fffffff").
-- UserId / UserName are copied, not foreign keys, so the log survives deleting a user.
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS "AuditLogs" (
    "Id"            INTEGER NOT NULL CONSTRAINT "PK_AuditLogs" PRIMARY KEY AUTOINCREMENT,
    "Timestamp"     TEXT    NOT NULL,
    "UserId"        TEXT    NULL,
    "UserName"      TEXT    NULL,
    "Category"      TEXT    NOT NULL,
    "Action"        TEXT    NOT NULL,
    "EntityType"    TEXT    NULL,
    "EntityId"      TEXT    NULL,
    "Summary"       TEXT    NOT NULL,
    "Changes"       TEXT    NULL,
    "IpAddress"     TEXT    NULL,
    "CorrelationId" TEXT    NULL
);

-- Newest-first paging and date filters
CREATE INDEX IF NOT EXISTS "IX_AuditLogs_Timestamp" ON "AuditLogs" ("Timestamp");
-- History of one record
CREATE INDEX IF NOT EXISTS "IX_AuditLogs_EntityType_EntityId" ON "AuditLogs" ("EntityType", "EntityId");
-- "What did this user do"
CREATE INDEX IF NOT EXISTS "IX_AuditLogs_UserName" ON "AuditLogs" ("UserName");
-- Other changes made by the same request
CREATE INDEX IF NOT EXISTS "IX_AuditLogs_CorrelationId" ON "AuditLogs" ("CorrelationId");

-- -----------------------------------------------------------------------------
-- Data: the AuditLog.View permission, defaulted for the Admin role only
-- -----------------------------------------------------------------------------
INSERT OR IGNORE INTO "Permissions" ("Code", "Module", "Action", "Description", "SortOrder") VALUES
    ('AuditLog.View', 'AuditLog', 'View', 'See the audit log: who changed what, sign-ins and user management', 90);

INSERT OR IGNORE INTO "RolePermissions" ("RoleId", "PermissionCode")
SELECT r."Id", 'AuditLog.View' FROM "AspNetRoles" r WHERE r."NormalizedName" = 'ADMIN';

COMMIT;
