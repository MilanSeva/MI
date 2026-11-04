using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Utility;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace MahantInv.Web.Service
{
    public interface IInventoryService
    {
        /// <summary>Moves stock by <paramref name="change"/> (+ in, - out) and appends a history row.
        /// Stock may go below zero: goods are sometimes sold before their purchase is entered,
        /// and the purchase entry brings it back up.
        /// Does not save; the caller saves so the movement commits together with its own changes.</summary>
        Task<ProductInventory> ChangeStockAsync(int productId, double change, string refNo, string note, string userId);

        /// <summary>Sets stock to <paramref name="newQuantity"/> and appends a history row with the difference.
        /// Returns null (and writes nothing) when the quantity is unchanged. Does not save.</summary>
        Task<ProductInventory> SetStockAsync(int productId, double newQuantity, string refNo, string note, string userId);

        /// <summary>Sets every non-zero stock to 0 with one history row each, and saves. Returns how many products changed.</summary>
        Task<int> ResetAllStockAsync(string note, string userId);
    }

    /// <summary>
    /// The only place stock quantities change. Every movement updates ProductInventory and appends one
    /// ProductInventoryHistory row (Change = movement, Quantity = balance after); history is never edited or deleted.
    /// </summary>
    public class InventoryService : IInventoryService
    {
        // Quantities are doubles; ignore rounding noise when comparing
        private const double Tolerance = 0.000001;
        private readonly MIDbContext _context;

        public InventoryService(MIDbContext context)
        {
            _context = context;
        }

        public async Task<ProductInventory> ChangeStockAsync(int productId, double change, string refNo, string note, string userId)
        {
            ProductInventory inventory = await GetOrCreateInventoryAsync(productId);
            Apply(inventory, change, refNo, note, userId);
            return inventory;
        }

        public async Task<ProductInventory> SetStockAsync(int productId, double newQuantity, string refNo, string note, string userId)
        {
            if (newQuantity < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(newQuantity), "Stock can't be negative.");
            }
            ProductInventory inventory = await GetOrCreateInventoryAsync(productId);
            double change = newQuantity - inventory.Quantity;
            if (Math.Abs(change) < Tolerance)
            {
                return null;
            }
            Apply(inventory, change, refNo, note, userId);
            return inventory;
        }

        public async Task<int> ResetAllStockAsync(string note, string userId)
        {
            var inventories = await _context.ProductInventories.Where(pi => pi.Quantity != 0).ToListAsync();
            string refNo = "RESET-" + Meta.Now.ToString("yyyyMMddHHmmss");
            foreach (ProductInventory inventory in inventories)
            {
                Apply(inventory, -inventory.Quantity, refNo, note, userId);
            }
            await _context.SaveChangesAsync();
            return inventories.Count;
        }

        private async Task<ProductInventory> GetOrCreateInventoryAsync(int productId)
        {
            ProductInventory inventory = await _context.ProductInventories.SingleOrDefaultAsync(pi => pi.ProductId == productId);
            if (inventory == null)
            {
                inventory = new ProductInventory { ProductId = productId, Quantity = 0 };
                _context.ProductInventories.Add(inventory);
            }
            return inventory;
        }

        private void Apply(ProductInventory inventory, double change, string refNo, string note, string userId)
        {
            DateTime now = Meta.Now;
            inventory.Quantity += change;
            inventory.RefNo = refNo;
            inventory.LastModifiedById = userId;
            inventory.ModifiedAt = now;

            _context.ProductInventoryHistories.Add(new ProductInventoryHistory
            {
                ProductId = inventory.ProductId,
                Change = change,
                Quantity = inventory.Quantity,
                RefNo = refNo,
                Note = note,
                LastModifiedById = userId,
                ModifiedAt = now
            });
        }
    }
}
