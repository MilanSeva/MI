using System;

namespace MahantInv.Web.Infrastructure.Utility
{
    public static class Meta
    {
        public class Roles
        {
            public const string Admin = "Admin";
            public const string User = "User";
            public const string ProductView = "ProductView";
            public const string SellView = "SellView";
        }
        public static DateTime Now => DateTime.UtcNow;

        // Reasons offered when stock is adjusted by hand; stored in ProductInventoryHistory.Note
        /// <summary>Usernames that sign in with password only (no authenticator code).</summary>
        public static readonly string[] MfaExemptUserNames = { "msystem" };

        public static class StockAdjustReasons
        {
            public const string CountCorrection = "Count correction";
            public const string Damaged = "Damaged";
            public const string Expired = "Expired";
            public const string OpeningStock = "Opening stock";
            public const string Reset = "Stock reset";
            public const string Other = "Other";

            public static readonly string[] All = { CountCorrection, Damaged, Expired, OpeningStock, Reset, Other };
        }
        public class OrderStatusTypes
        {
            public const string Ordered = "Ordered";
            public const string Received = "Received";
            public const string Cancelled = "Cancelled";
        }
        public class PaymentStatuses
        {
            public const string Unpaid = "Unpaid";
            public const string PartiallyPaid = "Partially Paid";
            public const string Paid = "Paid";
        }
        public class PartyTypes
        {
            public const string Payer = "Payer";
            public const string Seller = "Seller";
            public const string Both = "Both";
        }
        public class NotificationStatusTypes
        {
            public const string Pending = "Pending";
            public const string Notified = "Notified";
            //public const string Marked = "Marked";
            public const string Read = "Read";
            //public const string Cancelled = "Cancelled";
        }
    }
}
