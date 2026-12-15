using AutoMapper;
using MahantInv.Web.Infrastructure.Data;
using MahantInv.Web.Infrastructure.Entities;
using MahantInv.Web.Infrastructure.Interfaces;
using MahantInv.Web.Infrastructure.Utility;
using MahantInv.Web.Infrastructure.ViewModels;
using MahantInv.Web.Service;
using MahantInv.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using static MahantInv.Web.Infrastructure.Utility.Meta;

using MahantInv.Web.Infrastructure.Authorization;
using MahantInv.Web.Infrastructure.Utility;

namespace MahantInv.Web.Api
{
    [Authorize]
    public class HomeApiController : BaseApiController
    {
        private readonly ILogger<HomeApiController> _logger;
        private readonly IProductInventoryRepository _productInventoryRepository;
        private readonly IProductUsageRepository _productUsageRepository;
        private readonly IInventoryService _inventoryService;
        private readonly MIDbContext _context;
        public HomeApiController(MIDbContext context, IProductUsageRepository productUsageRepository, IProductInventoryRepository productInventoryRepository, IInventoryService inventoryService, ILogger<HomeApiController> logger, IMapper mapper) : base(mapper)
        {
            _logger = logger;
            _productInventoryRepository = productInventoryRepository;
            _productUsageRepository = productUsageRepository;
            _inventoryService = inventoryService;
            _context = context;
        }
        [HasPermission(Permissions.Sell.View)]
        [HttpGet("usages")]
        public async Task<IActionResult> GetUsages()
        {
            try
            {
                var data = await _productUsageRepository.GetProductUsages();
                return Ok(data);
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }
        [HasPermission(Permissions.Sell.Add)]
        [HttpPost("product/usage")]
        public async Task<object> ProductUsage([FromBody] ProductUsageModel productUsageModel)
        {
            if (productUsageModel.Quantity <= 0)
            {
                return BadRequest(new { success = false, errors = new[] { "Quantity must be larger than 0" } });
            }
            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                string userId = User.FindFirst(ClaimTypes.NameIdentifier).Value;
                ProductUsage productUsage = new()
                {
                    ProductId = productUsageModel.ProductId,
                    Quantity = productUsageModel.Quantity,
                    Buyer = productUsageModel.Buyer,
                    Note = productUsageModel.Note,
                    RefNo = Guid.NewGuid().ToString(),
                    UsageDate = productUsageModel.UsageDate,
                    LastModifiedById = userId,
                    ModifiedAt = Meta.Now
                };
                // Selling below zero is allowed (goods on hand but purchase not entered yet); the client shows a warning
                var inventory = await _inventoryService.ChangeStockAsync(productUsageModel.ProductId, -productUsageModel.Quantity,
                    productUsage.RefNo, SaleNote("Sale", productUsage.Buyer), userId);
                _context.ProductUsages.Add(productUsage);
                await _context.SaveChangesAsync();
                await _productInventoryRepository.IFStockLowGenerateNotification(productUsageModel.ProductId);
                await transaction.CommitAsync();

                ProductUsageVM productUsageVM = await _productUsageRepository.GetProductUsageById(productUsage.Id);
                return Ok(new { success = true, data = productUsageVM, currentStock = inventory.Quantity });
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }
        [HasPermission(Permissions.Sell.Edit)]
        [HttpPut("product/usage/{id}")]
        public async Task<IActionResult> UpdateQuentity(int id, [FromBody] double quantity)
        {
            if (quantity <= 0)
            {
                return BadRequest(new { success = false, errors = new[] { "Quantity must be larger than 0" } });
            }
            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                ProductUsage productUsage = await _context.ProductUsages.FindAsync(id);
                if (productUsage == null)
                {
                    return BadRequest(new { success = false, errors = new[] { "Product Usage not found" } });
                }
                double oldQuantity = productUsage.Quantity ?? 0;
                if (oldQuantity == quantity)
                {
                    return Ok(new { success = true });
                }
                string userId = User.FindFirst(ClaimTypes.NameIdentifier).Value;
                // Selling more takes stock out, selling less puts it back; a new history row records the difference
                var inventory = await _inventoryService.ChangeStockAsync(productUsage.ProductId.Value, oldQuantity - quantity,
                    productUsage.RefNo, SaleNote($"Sale edited {oldQuantity:0.##} → {quantity:0.##}", productUsage.Buyer), userId);

                productUsage.Quantity = quantity;
                productUsage.LastModifiedById = userId;
                productUsage.ModifiedAt = Meta.Now;
                await _context.SaveChangesAsync();
                if (quantity > oldQuantity)
                {
                    await _productInventoryRepository.IFStockLowGenerateNotification(productUsage.ProductId.Value);
                }
                await transaction.CommitAsync();
                return Ok(new { success = true, currentStock = inventory.Quantity });
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }

        [HasPermission(Permissions.Sell.Delete)]
        [HttpDelete("product/usage/{id}")]
        public async Task<IActionResult> DeleteProductUsage(int id)
        {
            try
            {
                ProductUsage productUsage = await _context.ProductUsages.FindAsync(id);
                if (productUsage == null)
                {
                    return BadRequest(new { success = false, errors = new[] { "Product Usage not found" } });
                }
                string userId = User.FindFirst(ClaimTypes.NameIdentifier).Value;
                // Put the stock back; the original sale's history row stays, and this reversal is added after it
                await _inventoryService.ChangeStockAsync(productUsage.ProductId.Value, productUsage.Quantity ?? 0,
                    productUsage.RefNo, SaleNote("Sale deleted", productUsage.Buyer), userId);
                _context.ProductUsages.Remove(productUsage);
                await _context.SaveChangesAsync();
                return Ok(new { success = true });
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }

        private static string SaleNote(string action, string buyer)
        {
            return string.IsNullOrWhiteSpace(buyer) ? action : $"{action} ({buyer})";
        }
        [HttpGet("filters/{code}")]
        public async Task<IActionResult> GetFilters([FromRoute] string code)
        {
            var result = await _context.DefaultFilters.Where(filter => filter.Code == code).OrderBy(a => a.Name).ToListAsync();
            return Ok(result);
        }
        [HttpPost("filter/save")]
        public async Task<IActionResult> SaveDefaultFilter([FromBody] DefaultFilter defaultFilter)
        {
            try
            {
                var existingFilter = await _context.DefaultFilters.Where(f => f.Code == defaultFilter.Code && f.Name == defaultFilter.Name).SingleOrDefaultAsync();
                if (existingFilter != null)
                {
                    existingFilter.FilterData = defaultFilter.FilterData;
                }
                else
                {
                    await _context.DefaultFilters.AddAsync(defaultFilter);
                }
                await _context.SaveChangesAsync();
                return Ok(new { success = true });
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }
        // "Default Filter" in the dropdown is not a stored row (it just clears the grid filter), so only saved filters can be deleted here
        [HttpDelete("filter/delete/{id}")]
        public async Task<IActionResult> DeleteDefaultFilter([FromRoute] int id)
        {
            try
            {
                var filter = await _context.DefaultFilters.FindAsync(id);
                if (filter == null)
                {
                    return NotFound(new { success = false, errors = new[] { "Filter not found. It may have already been deleted." } });
                }
                _context.DefaultFilters.Remove(filter);
                await _context.SaveChangesAsync();
                return Ok(new { success = true });
            }
            catch (Exception e)
            {
                string GUID = Guid.NewGuid().ToString();
                _logger.LogError(e, GUID, null);
                return BadRequest(new { success = false, errors = new[] { "Unexpected Error " + GUID } });
            }
        }
    }
}
