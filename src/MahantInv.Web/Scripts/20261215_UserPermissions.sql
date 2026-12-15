-- =============================================================================
-- Migration : User management + screen permissions
-- Database  : SQLite (MahantInventory.db)
-- Date      : 2026-12-15
--
-- Adds:
--   Permissions     : catalog of screen permissions ("Module.Action", e.g. Product.Edit)
--   RolePermissions : default permissions a user gets when created with / moved to a role
--   UserPermissions : permissions each non-Admin user actually holds
--
-- Admins hold every permission implicitly; only Admins can manage users.
--
-- Data:
--   * the permission catalog (kept in sync with Infrastructure/Utility/Permissions.cs)
--   * role defaults for Admin, User, ProductView and SellView
--   * existing non-Admin users get their role's defaults, so nobody loses access
--
-- The app applies this automatically on startup (Infrastructure/Data/SchemaUpgrader.cs
-- creates the tables, SeedScripts/PermissionSeeder.cs inserts the data), so running it
-- by hand is only needed for a database the app hasn't opened yet.
--
-- Usage     : sqlite3 MahantInventory.db < Scripts/20261215_UserPermissions.sql
-- Idempotent: safe to run more than once (IF NOT EXISTS / INSERT OR IGNORE).
-- =============================================================================

PRAGMA foreign_keys = ON;

BEGIN TRANSACTION;

-- -----------------------------------------------------------------------------
-- Table: Permissions
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS "Permissions" (
    "Code"        TEXT    NOT NULL CONSTRAINT "PK_Permissions" PRIMARY KEY,
    "Module"      TEXT    NOT NULL,
    "Action"      TEXT    NOT NULL,
    "Description" TEXT    NULL,
    "SortOrder"   INTEGER NOT NULL DEFAULT 0
);

-- -----------------------------------------------------------------------------
-- Table: RolePermissions
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS "RolePermissions" (
    "RoleId"         TEXT NOT NULL,
    "PermissionCode" TEXT NOT NULL,
    CONSTRAINT "PK_RolePermissions" PRIMARY KEY ("RoleId", "PermissionCode"),
    CONSTRAINT "FK_RolePermissions_AspNetRoles_RoleId"
        FOREIGN KEY ("RoleId") REFERENCES "AspNetRoles" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_RolePermissions_Permissions_PermissionCode"
        FOREIGN KEY ("PermissionCode") REFERENCES "Permissions" ("Code") ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS "IX_RolePermissions_PermissionCode"
    ON "RolePermissions" ("PermissionCode");

-- -----------------------------------------------------------------------------
-- Table: UserPermissions
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS "UserPermissions" (
    "UserId"         TEXT NOT NULL,
    "PermissionCode" TEXT NOT NULL,
    CONSTRAINT "PK_UserPermissions" PRIMARY KEY ("UserId", "PermissionCode"),
    CONSTRAINT "FK_UserPermissions_AspNetUsers_UserId"
        FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_UserPermissions_Permissions_PermissionCode"
        FOREIGN KEY ("PermissionCode") REFERENCES "Permissions" ("Code") ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS "IX_UserPermissions_PermissionCode"
    ON "UserPermissions" ("PermissionCode");

-- -----------------------------------------------------------------------------
-- Data: permission catalog
-- -----------------------------------------------------------------------------
INSERT OR IGNORE INTO "Permissions" ("Code", "Module", "Action", "Description", "SortOrder") VALUES
    ('Dashboard.View',  'Dashboard', 'View',   'See the dashboard', 10),

    ('Sell.View',       'Sell',      'View',   'See the Sell Products page and sales list', 20),
    ('Sell.Add',        'Sell',      'Add',    'Record a sale (Sell Products, Quick Sell, Product page)', 21),
    ('Sell.Edit',       'Sell',      'Edit',   'Change the quantity of a sale', 22),
    ('Sell.Delete',     'Sell',      'Delete', 'Delete a sale', 23),

    ('Product.View',    'Product',   'View',   'See products and stock history', 30),
    ('Product.Add',     'Product',   'Add',    'Create products', 31),
    ('Product.Edit',    'Product',   'Edit',   'Edit products, images and adjust stock', 32),
    ('Product.Delete',  'Product',   'Delete', 'Delete products', 33),

    ('Purchase.View',   'Purchase',  'View',   'See purchase orders', 40),
    ('Purchase.Add',    'Purchase',  'Add',    'Place purchase orders', 41),
    ('Purchase.Edit',   'Purchase',  'Edit',   'Edit, receive and cancel purchase orders', 42),
    ('Purchase.Delete', 'Purchase',  'Delete', 'Delete purchase orders', 43),

    ('Party.View',      'Party',     'View',   'See parties', 50),
    ('Party.Add',       'Party',     'Add',    'Create parties', 51),
    ('Party.Edit',      'Party',     'Edit',   'Edit parties', 52),

    ('Storage.View',    'Storage',   'View',   'See storages', 60),
    ('Storage.Add',     'Storage',   'Add',    'Create storages', 61),
    ('Storage.Edit',    'Storage',   'Edit',   'Edit storages', 62),

    ('UnitType.View',   'UnitType',  'View',   'See unit types', 70),
    ('UnitType.Add',    'UnitType',  'Add',    'Create unit types', 71),
    ('UnitType.Delete', 'UnitType',  'Delete', 'Delete unit types', 72),

    ('Reports.View',    'Reports',   'View',   'See stock and usage reports', 80);

-- -----------------------------------------------------------------------------
-- Data: role defaults
-- Admin and User: everything. ProductView: see products. SellView: record sales (Quick Sell).
-- -----------------------------------------------------------------------------
INSERT OR IGNORE INTO "RolePermissions" ("RoleId", "PermissionCode")
SELECT r."Id", p."Code"
FROM "AspNetRoles" r
CROSS JOIN "Permissions" p
WHERE r."NormalizedName" IN ('ADMIN', 'USER')
  -- The audit log (Scripts/20261215_AuditLog.sql) is granted per user by an Admin, never by role
  AND NOT (r."NormalizedName" = 'USER' AND p."Code" = 'AuditLog.View');

INSERT OR IGNORE INTO "RolePermissions" ("RoleId", "PermissionCode")
SELECT r."Id", 'Product.View' FROM "AspNetRoles" r WHERE r."NormalizedName" = 'PRODUCTVIEW';

INSERT OR IGNORE INTO "RolePermissions" ("RoleId", "PermissionCode")
SELECT r."Id", 'Sell.Add' FROM "AspNetRoles" r WHERE r."NormalizedName" = 'SELLVIEW';

-- -----------------------------------------------------------------------------
-- Data: existing non-Admin users keep the access their role gave them.
-- Only users that hold no permissions yet are filled in, so a re-run does not
-- undo permissions an Admin has since taken away from someone... unless that
-- Admin took away every single one; re-run with care after go-live.
-- -----------------------------------------------------------------------------
INSERT OR IGNORE INTO "UserPermissions" ("UserId", "PermissionCode")
SELECT ur."UserId", rp."PermissionCode"
FROM "AspNetUserRoles" ur
JOIN "AspNetRoles" r      ON r."Id" = ur."RoleId"
JOIN "RolePermissions" rp ON rp."RoleId" = ur."RoleId"
WHERE r."NormalizedName" <> 'ADMIN'
  AND NOT EXISTS (SELECT 1 FROM "UserPermissions" up WHERE up."UserId" = ur."UserId");

COMMIT;
