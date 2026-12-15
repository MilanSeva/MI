using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MahantInv.Web.Infrastructure.Entities
{
    /// <summary>
    /// One tracked event: a data change (written automatically by AuditSaveChangesInterceptor)
    /// or a security / user-management event (written by IAuditService). Rows are never edited.
    /// </summary>
    [Table("AuditLogs")]
    public class AuditLog
    {
        public long Id { get; set; }

        /// <summary>UTC.</summary>
        public DateTime Timestamp { get; set; }

        /// <summary>Null for the system (startup seeding, background jobs) and failed sign-ins of unknown users.</summary>
        [MaxLength(450)]
        public string UserId { get; set; }
        [MaxLength(256)]
        public string UserName { get; set; }

        /// <summary>Data, Security or UserManagement (see AuditCategories).</summary>
        [Required, MaxLength(30)]
        public string Category { get; set; }
        /// <summary>Created, Updated, Deleted, SignedIn, SignInFailed, ... (see AuditActions).</summary>
        [Required, MaxLength(50)]
        public string Action { get; set; }

        [MaxLength(100)]
        public string EntityType { get; set; }
        [MaxLength(100)]
        public string EntityId { get; set; }

        [Required, MaxLength(500)]
        public string Summary { get; set; }

        /// <summary>JSON array of { field, old, new }; null when there is nothing field-level to show.</summary>
        public string Changes { get; set; }

        [MaxLength(64)]
        public string IpAddress { get; set; }

        /// <summary>Same value for every row written by one web request, to show related changes together.</summary>
        [MaxLength(100)]
        public string CorrelationId { get; set; }
    }
}
