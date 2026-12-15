using MahantInv.Web.Infrastructure.Identity;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MahantInv.Web.Infrastructure.Entities
{
    /// <summary>A screen permission such as "Product.Edit". The catalog lives in Utility/Permissions.cs.</summary>
    [Table("Permissions")]
    public class Permission
    {
        [Key, MaxLength(100)]
        public string Code { get; set; }
        [Required, MaxLength(50)]
        public string Module { get; set; }
        [Required, MaxLength(20)]
        public string Action { get; set; }
        [MaxLength(250)]
        public string Description { get; set; }
        public int SortOrder { get; set; }
    }

    /// <summary>Default permissions given to a user when they are created with, or moved to, a role.</summary>
    [Table("RolePermissions")]
    public class RolePermission
    {
        public string RoleId { get; set; }
        public string PermissionCode { get; set; }

        [ForeignKey(nameof(RoleId))]
        public virtual MIIdentityRole Role { get; set; }
        [ForeignKey(nameof(PermissionCode))]
        public virtual Permission Permission { get; set; }
    }

    /// <summary>The permissions a (non-Admin) user actually holds.</summary>
    [Table("UserPermissions")]
    public class UserPermission
    {
        public string UserId { get; set; }
        public string PermissionCode { get; set; }

        [ForeignKey(nameof(UserId))]
        public virtual MIIdentityUser User { get; set; }
        [ForeignKey(nameof(PermissionCode))]
        public virtual Permission Permission { get; set; }
    }
}
