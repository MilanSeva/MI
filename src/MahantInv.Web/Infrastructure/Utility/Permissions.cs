using System.Collections.Generic;
using System.Linq;

namespace MahantInv.Web.Infrastructure.Utility
{
    /// <summary>
    /// Every screen permission an Admin can grant to a user. Codes are "Module.Action".
    /// Admins hold every permission implicitly; everyone else holds what is in UserPermissions.
    /// Keep in sync with Scripts/20261215_UserPermissions.sql.
    /// </summary>
    public static class Permissions
    {
        public static class Actions
        {
            public const string View = "View";
            public const string Add = "Add";
            public const string Edit = "Edit";
            public const string Delete = "Delete";
            public static readonly string[] All = { View, Add, Edit, Delete };
        }

        public static class Dashboard
        {
            public const string View = "Dashboard.View";
        }
        public static class Sell
        {
            public const string View = "Sell.View";
            public const string Add = "Sell.Add";
            public const string Edit = "Sell.Edit";
            public const string Delete = "Sell.Delete";
        }
        public static class Product
        {
            public const string View = "Product.View";
            public const string Add = "Product.Add";
            public const string Edit = "Product.Edit";
            public const string Delete = "Product.Delete";
        }
        public static class Purchase
        {
            public const string View = "Purchase.View";
            public const string Add = "Purchase.Add";
            public const string Edit = "Purchase.Edit";
            public const string Delete = "Purchase.Delete";
        }
        public static class Party
        {
            public const string View = "Party.View";
            public const string Add = "Party.Add";
            public const string Edit = "Party.Edit";
        }
        public static class Storage
        {
            public const string View = "Storage.View";
            public const string Add = "Storage.Add";
            public const string Edit = "Storage.Edit";
        }
        public static class UnitType
        {
            public const string View = "UnitType.View";
            public const string Add = "UnitType.Add";
            public const string Delete = "UnitType.Delete";
        }
        public static class Reports
        {
            public const string View = "Reports.View";
        }
        public static class AuditLog
        {
            public const string View = "AuditLog.View";
        }

        public record Definition(string Code, string Module, string Action, string Description, int SortOrder);

        /// <summary>The permission catalog, in display order.</summary>
        public static readonly IReadOnlyList<Definition> All = new List<Definition>
        {
            new(Dashboard.View,   "Dashboard", Actions.View,   "See the dashboard", 10),

            new(Sell.View,        "Sell",      Actions.View,   "See the Sell Products page and sales list", 20),
            new(Sell.Add,         "Sell",      Actions.Add,    "Record a sale (Sell Products, Quick Sell, Product page)", 21),
            new(Sell.Edit,        "Sell",      Actions.Edit,   "Change the quantity of a sale", 22),
            new(Sell.Delete,      "Sell",      Actions.Delete, "Delete a sale", 23),

            new(Product.View,     "Product",   Actions.View,   "See products and stock history", 30),
            new(Product.Add,      "Product",   Actions.Add,    "Create products", 31),
            new(Product.Edit,     "Product",   Actions.Edit,   "Edit products, images and adjust stock", 32),
            new(Product.Delete,   "Product",   Actions.Delete, "Delete products", 33),

            new(Purchase.View,    "Purchase",  Actions.View,   "See purchase orders", 40),
            new(Purchase.Add,     "Purchase",  Actions.Add,    "Place purchase orders", 41),
            new(Purchase.Edit,    "Purchase",  Actions.Edit,   "Edit, receive and cancel purchase orders", 42),
            new(Purchase.Delete,  "Purchase",  Actions.Delete, "Delete purchase orders", 43),

            new(Party.View,       "Party",     Actions.View,   "See parties", 50),
            new(Party.Add,        "Party",     Actions.Add,    "Create parties", 51),
            new(Party.Edit,       "Party",     Actions.Edit,   "Edit parties", 52),

            new(Storage.View,     "Storage",   Actions.View,   "See storages", 60),
            new(Storage.Add,      "Storage",   Actions.Add,    "Create storages", 61),
            new(Storage.Edit,     "Storage",   Actions.Edit,   "Edit storages", 62),

            new(UnitType.View,    "UnitType",  Actions.View,   "See unit types", 70),
            new(UnitType.Add,     "UnitType",  Actions.Add,    "Create unit types", 71),
            new(UnitType.Delete,  "UnitType",  Actions.Delete, "Delete unit types", 72),

            new(Reports.View,     "Reports",   Actions.View,   "See stock and usage reports", 80),

            new(AuditLog.View,    "AuditLog",  Actions.View,   "See the audit log: who changed what, sign-ins and user management", 90),
        };

        public static readonly IReadOnlySet<string> AllCodes = All.Select(p => p.Code).ToHashSet();

        /// <summary>
        /// Permissions a user gets when created with, or moved to, a role.
        /// The Admin can then grant or take away individual permissions per user.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string[]> RoleDefaults = new Dictionary<string, string[]>
        {
            [Meta.Roles.Admin] = All.Select(p => p.Code).ToArray(),
            // The audit log is for Admins and the users an Admin picks, so it is not a role default
            [Meta.Roles.User] = All.Select(p => p.Code).Where(c => c != AuditLog.View).ToArray(),
            [Meta.Roles.ProductView] = new[] { Product.View },
            [Meta.Roles.SellView] = new[] { Sell.Add },
        };

        /// <summary>Pages in the order a user lands on after sign-in: the first one they may open.</summary>
        public static readonly IReadOnlyList<(string Permission, string Url)> LandingPages = new List<(string, string)>
        {
            (Dashboard.View, "/"),
            (Sell.View, "/Home/Sell"),
            (Sell.Add, "/Home/QuickSell"),
            (Product.View, "/Product/Index"),
            (Purchase.View, "/Order/Index"),
            (Party.View, "/Party/Index"),
            (Storage.View, "/Storage/Index"),
            (UnitType.View, "/UnitType/Index"),
            (Reports.View, "/StockReport/Index"),
            (AuditLog.View, "/AuditLog/Index"),
        };
    }
}
