using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Infrastructure;
using MahantInv.Web.Infrastructure.Interfaces;
using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace MahantInv.Web.Infrastructure.Entities
{
    /// <summary>
    /// Append-only stock ledger. Each row is one stock movement:
    /// <see cref="Change"/> is the movement (+ in, - out) and <see cref="Quantity"/> is the balance after it.
    /// Rows written before the ledger was made append-only have no Change/Note.
    /// </summary>
    [Table("ProductInventoryHistory")]
    public class ProductInventoryHistory : BaseEntity, IAggregateRoot
    {
        public int? ProductId { get; set; }
        public double? Quantity { get; set; }
        public double? Change { get; set; }
        public string RefNo { get; set; }
        public string Note { get; set; }
        public string LastModifiedById { get; set; }
        public DateTime? ModifiedAt { get; set; }

        [ForeignKey("LastModifiedById")]
        [InverseProperty("ProductInventoryHistories")]
        public virtual MIIdentityUser LastModifiedBy { get; set; }

        [ForeignKey("ProductId")]
        [InverseProperty("ProductInventoryHistories")]
        public virtual Product Product { get; set; }
    }
}
