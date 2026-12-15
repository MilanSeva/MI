using Ardalis.EFCore.Extensions;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Identity;
using MahantInv.Web.Infrastructure;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MahantInv.Web.Infrastructure.Data
{
    public class MIDbContext : IdentityDbContext<MIIdentityUser, MIIdentityRole,string, IdentityUserClaim<string>, MIIdentityUserRole, IdentityUserLogin<string>,
        IdentityRoleClaim<string>, IdentityUserToken<string>>
    {
        private readonly IMediator _mediator;

        public MIDbContext(DbContextOptions<MIDbContext> options, IMediator mediator)
            : base(options)
        {
            _mediator = mediator;
        }

        public virtual DbSet<Buyer> Buyers { get; set; }
        public virtual DbSet<DefaultFilter> DefaultFilters { get; set; }

        public virtual DbSet<Notification> Notifications { get; set; }

        public virtual DbSet<Order> Orders { get; set; }
        public virtual DbSet<OrderDocument> OrderDocuments { get; set; }

        public virtual DbSet<OrderStatusType> OrderStatusTypes { get; set; }

        public virtual DbSet<OrderTransaction> OrderTransactions { get; set; }

        public virtual DbSet<Party> Parties { get; set; }

        public virtual DbSet<PartyCategory> PartyCategories { get; set; }

        public virtual DbSet<PaymentType> PaymentTypes { get; set; }

        public virtual DbSet<Product> Products { get; set; }
        public virtual DbSet<ProductExpiry> ProductExpiries { get; set; }

        public virtual DbSet<ProductInventory> ProductInventories { get; set; }

        public virtual DbSet<ProductInventoryHistory> ProductInventoryHistories { get; set; }

        public virtual DbSet<ProductStorage> ProductStorages { get; set; }

        public virtual DbSet<ProductUsage> ProductUsages { get; set; }

        public virtual DbSet<Storage> Storages { get; set; }

        public virtual DbSet<Category> Categories { get; set; }

        public virtual DbSet<ProductCategory> ProductCategories { get; set; }

        public virtual DbSet<UnitType> UnitTypes { get; set; }

        public virtual DbSet<Permission> Permissions { get; set; }
        public virtual DbSet<RolePermission> RolePermissions { get; set; }
        public virtual DbSet<UserPermission> UserPermissions { get; set; }

        public virtual DbSet<AuditLog> AuditLogs { get; set; }
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.ApplyAllConfigurationsFromCurrentAssembly();

            //// Configure MIIdentityUserRole Relationship
            //modelBuilder.Entity<MIIdentityUserRole>()
            //    .HasKey(ur => new { ur.UserId, ur.RoleId }); // Composite primary key

            //modelBuilder.Entity<MIIdentityUserRole>()
            //    .HasOne(ur => ur.User)
            //    .WithMany(u => u.UserRoles)
            //    .HasForeignKey(ur => ur.UserId)
            //    .IsRequired();


            modelBuilder.Entity<MIIdentityUser>(b =>
            {

                // Each User can have many entries in the UserRole join table
                b.HasMany(e => e.UserRoles)
                    .WithOne(e => e.User)
                    .HasForeignKey(ur => ur.UserId)
                    .IsRequired();
            });

            modelBuilder.Entity<MIIdentityRole>(b =>
            {
                // Each Role can have many entries in the UserRole join table
                b.HasMany(e => e.UserRoles)
                    .WithOne(e => e.Role)
                    .HasForeignKey(ur => ur.RoleId)
                    .IsRequired();
            });

            // Ensure tables match default Identity structure
            modelBuilder.Entity<MIIdentityUser>().ToTable("AspNetUsers");
            modelBuilder.Entity<MIIdentityRole>().ToTable("AspNetRoles");
            modelBuilder.Entity<MIIdentityUserRole>().ToTable("AspNetUserRoles");
            // alternately this is built-in to EF Core 2.2
            //modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

            modelBuilder.Entity<Order>(entity =>
            {


                entity.HasOne(d => d.LastModifiedBy).WithMany(p => p.Orders);

                entity.HasOne(d => d.Product).WithMany(p => p.Orders);

                entity.HasOne(d => d.Status).WithMany(p => p.Orders);
            });

            modelBuilder.Entity<OrderTransaction>(entity =>
            {
                entity.HasOne(d => d.Order).WithMany(p => p.OrderTransactions);

                entity.HasOne(d => d.Party).WithMany(p => p.OrderTransactions);

                entity.HasOne(d => d.PaymentType).WithMany(p => p.OrderTransactions);
            });

            modelBuilder.Entity<Party>(entity =>
            {


                entity.HasOne(d => d.Category).WithMany(p => p.Parties);

                entity.HasOne(d => d.LastModifiedBy).WithMany(p => p.Parties);
            });

            modelBuilder.Entity<Product>(entity =>
            {
                entity.HasOne(d => d.LastModifiedBy).WithMany(p => p.Products);
            });

            modelBuilder.Entity<ProductInventory>(entity =>
            {

                entity.HasIndex(d => d.ProductId).IsUnique();
                entity.HasOne(d => d.LastModifiedBy).WithMany(p => p.ProductInventories);

                entity.HasOne(d => d.Product).WithOne(p => p.ProductInventory);
            });

            modelBuilder.Entity<ProductInventoryHistory>(entity =>
            {


                entity.HasOne(d => d.LastModifiedBy).WithMany(p => p.ProductInventoryHistories);

                entity.HasOne(d => d.Product).WithMany(p => p.ProductInventoryHistories);
            });

            modelBuilder.Entity<ProductStorage>(entity =>
            {
                entity.HasOne(d => d.Product).WithMany(p => p.ProductStorages);

                entity.HasOne(d => d.Storage).WithMany();
            });

            modelBuilder.Entity<Category>(entity =>
            {
                // NOCASE keeps "Electronics" and "electronics" from becoming two categories
                entity.Property(d => d.Name).UseCollation("NOCASE");
                entity.HasIndex(d => d.Name).IsUnique();
            });

            modelBuilder.Entity<ProductCategory>(entity =>
            {
                entity.HasIndex(d => new { d.ProductId, d.CategoryId }).IsUnique();
                entity.HasIndex(d => d.CategoryId);

                entity.HasOne(d => d.Product).WithMany(p => p.ProductCategories)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(d => d.Category).WithMany(p => p.ProductCategories)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ProductUsage>(entity =>
            {
                entity.HasOne(d => d.LastModifiedBy).WithMany(p => p.ProductUsages);

                entity.HasOne(d => d.Product).WithMany(p => p.ProductUsages);
            });

            modelBuilder.Entity<Storage>(entity =>
            {

            });
            modelBuilder.Entity<DefaultFilter>(entity =>
            {

            });
            modelBuilder.Entity<OrderDocument>(entity =>
            {
                entity.HasOne(d => d.Order).WithMany(p => p.OrderDocuments);
            });

            modelBuilder.Entity<RolePermission>(entity =>
            {
                entity.HasKey(d => new { d.RoleId, d.PermissionCode });
                entity.HasIndex(d => d.PermissionCode);
                entity.HasOne(d => d.Role).WithMany().HasForeignKey(d => d.RoleId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(d => d.Permission).WithMany().HasForeignKey(d => d.PermissionCode).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<UserPermission>(entity =>
            {
                entity.HasKey(d => new { d.UserId, d.PermissionCode });
                entity.HasIndex(d => d.PermissionCode);
                entity.HasOne(d => d.User).WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(d => d.Permission).WithMany().HasForeignKey(d => d.PermissionCode).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AuditLog>(entity =>
            {
                entity.HasIndex(d => d.Timestamp);
                entity.HasIndex(d => new { d.EntityType, d.EntityId });
                entity.HasIndex(d => d.UserName);
                entity.HasIndex(d => d.CorrelationId);
            });

            modelBuilder.Entity<ProductExpiry>(entity =>
            {
                entity.HasOne(d => d.Product).WithMany(p => p.ProductExpiries);
                entity.HasOne(d => d.Order).WithMany(p => p.ProductExpiries);
            });

        }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = new CancellationToken())
        {
            int result = await base.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            // ignore events if no dispatcher provided
            if (_mediator == null) return result;

            // dispatch events only if save was successful
            var entitiesWithEvents = ChangeTracker.Entries<BaseEntity>()
                .Select(e => e.Entity)
                .Where(e => e.Events.Any())
                .ToArray();

            foreach (var entity in entitiesWithEvents)
            {
                var events = entity.Events.ToArray();
                entity.Events.Clear();
                foreach (var domainEvent in events)
                {
                    await _mediator.Publish(domainEvent).ConfigureAwait(false);
                }
            }

            return result;
        }

        public override int SaveChanges()
        {
            return SaveChangesAsync().GetAwaiter().GetResult();
        }
    }
}